using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// A field that stands in several places, each with a font, a size, a colour (/DA) and an alignment (/Q) of its own
/// (NUXPDF-135): each is drawn with its own, and with those of the field or the form where it has none.
/// </summary>
public static class FieldInSeveralPlacesTests
{
    private const string Red = "/DA (/Helv 24 Tf 1 0 0 rg) /Q 1", Blue = "/DA (/Cour 7 Tf 0 0 1 rg) /Q 2";

    /// <summary>One field with a widget for each of the texts given, which are the entries the widgets have of their own.</summary>
    private static byte[] File(string form, string field, params string[] places) => RawPdf.Build("/Root 1 0 R", [
        $"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R] /DR <</Font <</Helv 5 0 R /Cour 6 0 R /Zapf 7 0 R /Sub 8 0 R>>>> {form}>>>>",
        "<</Type /Pages /Kids [3 0 R] /Count 1>>",
        $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 400 600] /Resources <<>> /Annots [{Kids(places)}]>>",
        $"<</T (name) {(field.Contains("/FT", StringComparison.Ordinal) ? "" : "/FT /Tx")} {field} /Kids [{Kids(places)}]>>",
        "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>",
        "<</Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding>>",
        "<</Type /Font /Subtype /Type1 /BaseFont /ZapfDingbats>>",
        "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /Unknown>>",
        .. places.Select((own, i) => $"<</Type /Annot /Subtype /Widget /Parent 4 0 R /P 3 0 R /F 4 {(own.Contains("/Rect", StringComparison.Ordinal) ? "" : $"/Rect [20 {540 - 50 * i} 380 {580 - 50 * i}]")} {own}>>")]);

    private static string Kids(string[] places) => string.Join(" ", places.Select((_, i) => $"{9 + i} 0 R"));

    private static string? Drawn(PdfDocument doc, int place) =>
        ((PdfDictionary)doc.Form!["name"].Dictionary.GetArray("Kids")![place]).GetDict("AP")?.Get("N") is PdfStream stream ? Encoding.Latin1.GetString(stream.Decode()) : null;

    private static IEnumerable<string> DrawnByFlatten(PdfDocument doc) =>
        doc.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Select(form => Encoding.Latin1.GetString(((PdfStream)form.Resolve()).Decode()));

    private static bool AsksViewers(PdfDocument doc) => doc.Catalog.GetDict("AcroForm")!.Get("NeedAppearances") is PdfBool { Value: true };

    private static PdfDocument Set(byte[] file, string value = "Ann Lee", bool strict = false)
    {
        var doc = PdfDocument.Open(file, new PdfOpenOptions { Strict = strict });
        doc.Form!["name"].SetValue(value);
        return doc;
    }

    /// <summary>The font, size and colour of a drawing, and where its text starts across.</summary>
    private static string Look(string? drawn)
    {
        var look = System.Text.RegularExpressions.Regex.Match(drawn ?? "nothing", @"BT (.*?) 1 0 0 1 (\S+) \S+ Tm|BT (.*?) (\S+) \S+ Td");
        return look.Success ? look.Groups[1].Value + look.Groups[3].Value + " at " + look.Groups[2].Value + look.Groups[4].Value : drawn ?? "nothing";
    }

    [Theory]
    [InlineData("/DA (/Helv 0 Tf 0 g)", "/DA (/Helv 11 Tf 0 g)")]   // the field has a look
    [InlineData("/DA (/Helv 11 Tf 0 g)", "")]                      // the form alone has one
    [InlineData("", "")]                                            // none but the places have
    public static void EachPlaceIsDrawnWithItsOwnLook(string form, string field)
    {
        bool any = form.Length > 0;
        var doc = Set(File(form, field, any ? [Red, Blue, ""] : [Red, Blue]), strict: true);
        // 24 points of Helvetica are 89.4 wide and 7 of Courier 29.4, in a field of 360.
        Equal("/Helv 24 Tf 1 0 0 rg at 135.3", Look(Drawn(doc, 0)), "the first place:");
        Equal("/Cour 7 Tf 0 0 1 rg at 328.6", Look(Drawn(doc, 1)), "the second place:");
        if (any) Equal("/Helv 11 Tf 0 g at 2", Look(Drawn(doc, 2)), "a place without a look of its own:");
        True(!AsksViewers(doc), "every place is drawn");
        Equal(0, doc.Warnings.Count, "warnings:");
        RoundTrip(doc);
        doc.Form!.Flatten();
        Assert.Equal(any ? "Ann Lee Ann Lee Ann Lee" : "Ann Lee Ann Lee", string.Join(' ', IndependentReader.TextOf(TestOutput.Record(doc.ToArray())).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
    }

    /// <summary>A letter and its accent (U+0301) are joined in each place, in the font of that place.</summary>
    [Fact]
    public static void ASeparateAccentIsJoinedInEachPlace()
    {
        byte[] file = File("/DA (/Helv 11 Tf 0 g)", "", Red, Blue, "");
        PdfDocument whole = Set(file, "Ren\u00E9e"), apart = Set(file, "Rene\u0301e");
        for (int place = 0; place < 3; place++)
        {
            Assert.Contains(" Tj", Drawn(whole, place));
            Equal(Drawn(whole, place)!, Drawn(apart, place)!, $"place {place}:");
        }
        Equal("Rene\u0301e", apart.Form!["name"].Value!, "the value:");
        Equal(0, apart.Warnings.Count, "warnings:");
        foreach (var doc in new[] { whole, apart }) doc.Form!.Flatten();
        Assert.Equal(DrawnByFlatten(whole), DrawnByFlatten(apart));
    }

    /// <summary>The place first, then the field, then the form. An alignment of 0 is one too.</summary>
    [Fact]
    public static void TheAlignmentIsThatOfThePlaceThenOfTheFieldThenOfTheForm()
    {
        const string look = "/DA (/Helv 11 Tf 0 g)";
        Equal("/Helv 11 Tf 0 g at 317.025", Look(Drawn(Set(File(look + " /Q 2", "", "")), 0)), "of the form:");
        Equal("/Helv 11 Tf 0 g at 159.5125", Look(Drawn(Set(File(look + " /Q 2", "/Q 1", "")), 0)), "of the field:");
        Equal("/Helv 11 Tf 0 g at 2", Look(Drawn(Set(File(look + " /Q 2", "/Q 1", "/Q 0")), 0)), "of the place:");
    }

    /// <summary>Flatten draws the value of a file that has no drawings by the same rules.</summary>
    [Fact]
    public static void FlattenDrawsEachPlaceWithItsOwnLook()
    {
        var doc = PdfDocument.Open(File("", "/V (Ann Lee) /Q 2", Red, "/DA (/Helv 9 Tf 0 g)"));
        doc.Form!.Flatten();
        var looks = DrawnByFlatten(doc).Select(Look).Order(StringComparer.Ordinal).ToList();
        Equal("/Helv 24 Tf 1 0 0 rg at 135.3 | /Helv 9 Tf 0 g at 324.475", string.Join(" | ", looks), "the drawings:");
        RoundTrip(doc);
    }

    /// <summary>A list and a drop-down are drawn by Flatten alone.</summary>
    [Fact]
    public static void AListAndADropDownHaveTheLookOfEachPlaceToo()
    {
        foreach (int flags in new[] { 0, 1 << 17 })
        {
            var doc = PdfDocument.Open(File("/DA (/Helv 11 Tf 0 g)", $"/FT /Ch /Ff {flags} /Opt [(One) (Two)] /V (Two)", Red, ""));
            doc.Form!.Flatten();
            string all = string.Join('\n', DrawnByFlatten(doc));
            Assert.Contains("/Helv 24 Tf 1 0 0 rg", all);
            Assert.Contains("/Helv 11 Tf 0 g", all);
        }
    }

    [Fact]
    public static void ASizeOfZeroIsChosenForEachPlaceByItsOwnRectangle()
    {
        var doc = Set(File("/DA (/Helv 20 Tf 0 g)", "", "/DA (/Helv 0 Tf 0 g) /Rect [20 500 380 510]", "/DA (/Helv 0 Tf 0 g) /Rect [20 400 380 440]", "/DA (/Helv 0 Tf 0 g) /Rect [20 300 50 340]", ""));
        Equal("/Helv 6 Tf 0 g at 2", Look(Drawn(doc, 0)), "10 points high:");
        Equal("/Helv 12 Tf 0 g at 2", Look(Drawn(doc, 1)), "40 points high:");
        Equal("/Helv 6.97 Tf 0 g at 2", Look(Drawn(doc, 2)), "30 points wide:");
        Equal("/Helv 20 Tf 0 g at 2", Look(Drawn(doc, 3)), "without a size of its own:");
    }

    /// <summary>A place whose font cannot show the value is treated as a field is with such a font of its own.</summary>
    [Fact]
    public static void APlaceWhoseFontCannotShowTheValueIsLeftToTheViewerAndTheOthersAreDrawn()
    {
        foreach (string own in new[] { "/Zapf 12 Tf 0 g", "/Helv 12 Tf 0 g 2 Tr", "/Helv 12 Tf%c", "/Helv 12 Tf[", "/Helv 12 Tf<<", "/Helv 12 Tf/x" })
        {
            byte[] file = File("/DA (/Helv 11 Tf 0 g)", "", "", $"/DA ({own})");
            var doc = Set(file);
            Equal("/Helv 11 Tf 0 g at 2", Look(Drawn(doc, 0)), own + ", the place that can be drawn:");
            Equal(null, Drawn(doc, 1), own + ", the other:");
            True(AsksViewers(doc), own + ": it is left to the viewer");
            Equal(PdfWarningKind.FieldNotDrawn, Assert.Single(doc.Warnings).Kind, own + ", the warning:");
            string refusal = Assert.Throws<PdfNotSupportedException>(() => doc.Form!.Flatten()).Message;
            // The same words as for a field that has this look of its own.
            Equal(Assert.Throws<PdfNotSupportedException>(() => Set(File("", $"/DA ({own})", "")).Form!.Flatten()).Message, refusal, own + ", the refusal:");
        }
        // A font of text whose encoding is not known: that place is drawn in the built-in font for it (NUXPDF-141).
        var stand = Set(File("/DA (/Helv 11 Tf 0 g)", "", "", "/DA (/Sub 9 Tf 1 0 0 rg)"));
        Assert.Contains("1 0 0 rg /NuxF 9 Tf", Drawn(stand, 1) ?? "nothing was drawn");
        True(!AsksViewers(stand), "nothing is left to the viewer");
        stand.Form!.Flatten();
        string all = string.Join('\n', DrawnByFlatten(stand));
        Assert.Contains("1 0 0 rg /NuxF 9 Tf", all);
        Assert.Contains("/Helv 11 Tf 0 g", all);
    }

    /// <summary>A fault in the look of a place is told as one in that of the field, and with Strict thrown before anything is changed.</summary>
    [Fact]
    public static void AFaultInTheLookOfAPlaceIsAWarningAndWithStrictARefusal()
    {
        byte[] file = File("/DA (/Helv 11 Tf 0 g)", "/V (old)", "", "/DA (/Helv NaN Tf 0 g)");
        var doc = Set(file);
        Equal("ObjectRepaired FieldNotDrawn", string.Join(' ', doc.Warnings.Select(warning => warning.Kind)), "the warnings:");
        Assert.Equal(Set(File("", "/DA (/Helv NaN Tf 0 g)", "")).Warnings, doc.Warnings);
        Equal("/Helv 11 Tf 0 g at 2", Look(Drawn(doc, 0)), "the place that has no fault:");
        Equal(null, Drawn(doc, 1), "the one that has:");

        var strict = PdfDocument.Open(file, new PdfOpenOptions { Strict = true });
        Assert.Throws<PdfFormatException>(() => strict.Form!["name"].SetValue("Ann Lee"));
        Equal("old", strict.Form!["name"].Value, "the value after the refusal:");
        Equal(null, Drawn(strict, 0), "nothing was drawn:");
    }

    /// <summary>What is no look at all leaves a place to the look of the field, as before.</summary>
    [Theory]
    [InlineData("/DA 12 /Q (x)")]
    [InlineData("/DA null /Q null")]
    [InlineData("/DA /Helv /Q /Name")]
    [InlineData("/DA [(/Helv 5 Tf 0 g)] /Q [2]")]
    [InlineData("/DA 99 0 R /Q 99 0 R")]
    [InlineData("/DA 9 0 R /Q 9 0 R")]
    public static void AnEntryOfTheWrongKindIsNoLook(string own)
    {
        foreach (bool strict in new[] { false, true })
            Equal("/Helv 11 Tf 0 g at 317.025", Look(Drawn(Set(File("", "/DA (/Helv 11 Tf 0 g) /Q 2", own), strict: strict), 0)), own);
    }

    /// <summary>A default appearance that sets no font is no look: the place has that of the field, with an alignment of its own.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("0 g")]
    [InlineData("1 0 0 rg")]
    [InlineData("nonsense")]
    [InlineData("/Tf 12 0 g")]            // a font of the name Tf, which nothing sets
    [InlineData("/Helv 12/Tf 0 g")]
    [InlineData("/ATf 12 0 g")]
    [InlineData("/Helv 12Tf 0 g")]        // no operator: the number is not ended
    public static void ADefaultAppearanceThatSetsNoFontIsNoLook(string own)
    {
        foreach (bool strict in new[] { false, true })
        {
            var doc = Set(File("", "/DA (/Helv 11 Tf 0 g)", $"/DA ({own})", $"/DA ({own}) /Q 2"), strict: strict);
            Equal("/Helv 11 Tf 0 g at 2", Look(Drawn(doc, 0)), $"'{own}':");
            Equal("/Helv 11 Tf 0 g at 317.025", Look(Drawn(doc, 1)), $"'{own}', placed to the right:");
            Equal("", string.Join(" ", doc.Warnings), $"'{own}', warnings:");
            True(!AsksViewers(doc), "nothing is left to the viewer");
        }
    }

    /// <summary>What belongs to the field stays the field's: how many characters it takes, and what kind it is.</summary>
    [Fact]
    public static void TheFlagsAndTheGreatestLengthAreThoseOfTheField()
    {
        var doc = Set(File("/DA (/Helv 11 Tf 0 g)", "", "/Ff 8192 /MaxLen 3", ""));
        Equal(Drawn(doc, 1), Drawn(doc, 0), "a widget that says it is a password of 3 characters:");
    }

    /// <summary>Many places with looks of their own, some without end, cost what they weigh.</summary>
    [Fact]
    public static void ManyLooksCostWhatTheyWeigh()
    {
        string endless = "/DA (/Helv 12 Tf " + string.Concat(Enumerable.Repeat("0 g ", 50_000)) + ")";
        var places = Enumerable.Range(0, 4000).Select(i => $"/DA (/Helv {1 + i % 40} Tf 0 g) /Q {i % 3}").Append(endless).ToArray();
        long before = GC.GetAllocatedBytesForCurrentThread();
        var doc = Set(File("", "", places));
        long used = GC.GetAllocatedBytesForCurrentThread() - before;
        Equal("/Helv 40 Tf 0 g", Look(Drawn(doc, 3999)).Split(" at")[0], "the last place but one:");
        Equal(null, Drawn(doc, 4000), "the place with a look of 200,000 characters:");
        True(used < 200_000_000, $"4,001 places took {used:N0} bytes");
    }
}
