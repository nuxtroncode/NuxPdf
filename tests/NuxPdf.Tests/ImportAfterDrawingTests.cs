using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-162. A page is imported, something is drawn on the source, and a page is imported again. The resources of a
/// file are often objects of their own, which an import copied once: the later copy had the new content and not what
/// it is drawn with, so a text was lost.
/// </summary>
public static class ImportAfterDrawingTests
{
    private static readonly string[] Kinds = ["Font", "XObject", "ExtGState", "ColorSpace", "Pattern", "Shading", "Properties"];

    /// <summary>Two pages that share their resources, which are objects as the case says: "direct", "resources", "kinds", "both" or "chain", where each is reached through an object that is only a reference.</summary>
    private static byte[] File(string objects)
    {
        bool chain = objects == "chain";
        string resources = objects is "direct" or "kinds" ? "<<" + Listed(objects == "kinds") + ">>" : chain ? "20 0 R" : "6 0 R";
        string Listed(bool apart) => string.Join(" ", Kinds.Select((kind, i) => $"/{kind} {(apart ? $"{(chain ? 21 : 7) + i} 0 R" : $"<<{Held(kind)}>>")}"));
        string Held(string kind) => kind switch
        {
            "Font" => "/F1 14 0 R", "ExtGState" => "/G1 <</Type /ExtGState /LW 2 /D [[3 1] 0]>>", "ColorSpace" => "/C1 [/CalGray <</WhitePoint [0.95 1 1.08]>>]", _ => "",
        };
        var all = new List<string>
        {
            "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Count 2 /Kids [3 0 R 4 0 R]>>",
            $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Contents 5 0 R /Resources {resources}>>",
            $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Contents 5 0 R /Resources {resources}>>",
            // What the tests put into the shared resources is named, as a page brings only that of what other pages have too (NUXPDF-166).
            RawPdf.Stream("", "BT /F1 12 Tf 20 20 Td (as it was) Tj ET % /G1 /Mine /More"u8.ToArray()),
            $"<<{Listed(objects is "both" or "chain")}>>",
        };
        all.AddRange(Kinds.Select(kind => $"<<{Held(kind)}>>"));
        all.Add("<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>");
        while (all.Count < 19) all.Add("null");
        all.Add("6 0 R");
        all.AddRange(Kinds.Select((_, i) => $"{7 + i} 0 R"));
        return RawPdf.Build("/Root 1 0 R", [.. all]);
    }

    /// <summary>The names that the content of a page uses, each held to be in its resources.</summary>
    private static void EveryNameLeadsSomewhere(PdfPage page, int uses)
    {
        var found = Regex.Matches(ContentOf(page), @"/(\w+)[^/]*? (Tf|Do|gs)\b");
        foreach (Match use in found)
            True(page.Dictionary.GetDict("Resources")!.GetDict(use.Groups[2].Value switch { "Tf" => "Font", "Do" => "XObject", _ => "ExtGState" })?.Get(use.Groups[1].Value) is PdfDictionary or PdfStream,
                $"/{use.Groups[1].Value} {use.Groups[2].Value} leads to an object");
        Equal(uses, found.Select(use => use.Groups[1].Value).Distinct().Count(), "names that are used:");
    }

    [Theory, InlineData("direct"), InlineData("resources"), InlineData("kinds"), InlineData("both"), InlineData("chain")]
    public static void WhatWasDrawnSinceTheLastImportComesWithItsFontsAndPictures(string objects)
    {
        var source = PdfDocument.Open(File(objects));
        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);
        var g = source.Pages[0].Graphics;
        g.DrawString("drawn since", new PdfFont(PdfFontFamily.Arimo.Regular, 12), PdfColor.Black, 20, 60);
        g.SetOpacity(0.5);
        g.DrawImage(PdfImage.FromFile(Asset("logo.png")), 100, 60, 40);
        // The other page has the same resources, and was not imported yet: its first copy lacked them as well.
        source.Pages[1].Graphics.DrawString("on the other page", new PdfFont(PdfFontFamily.Tinos.Regular, 12), PdfColor.Black, 20, 60);
        target.ImportPages(source);
        g = source.Pages[0].Graphics;
        g.DrawString("and later still", new PdfFont(PdfFontFamily.Cousine.Regular, 12), PdfColor.Black, 20, 100);
        target.ImportPages(source, 0, 1);

        // qpdf warns of resources that are a reference to a reference, so that file is not among those it checks.
        var saved = objects == "chain" ? PdfDocument.Open(target.ToArray(), new PdfOpenOptions { Strict = true }) : RoundTrip(target);
        Equal(0, saved.Warnings.Count, "warnings:");
        int[] uses = [1, 4, 2, 5];
        for (int i = 0; i < 4; i++) EveryNameLeadsSomewhere(saved.Pages[i], uses[i]);
        // The copy that was there stays as it was, and everything is in the file once.
        Equal(1, saved.Pages[0].Dictionary.GetDict("Resources")!.GetDict("Font")!.Entries.Count, "fonts of the first copy:");
        PdfRef Held(int page, string kind, string prefix) => (PdfRef)saved.Pages[page].Dictionary.GetDict("Resources")!.GetDict(kind)!.Entries.Single(entry => entry.Key.StartsWith(prefix, StringComparison.Ordinal)).Value;
        True(ReferenceEquals(Held(0, "Font", "F1"), Held(1, "Font", "F1")) && ReferenceEquals(Held(1, "Font", "F1"), Held(3, "Font", "F1")), "the font of the file is there once");
        True(ReferenceEquals(Held(1, "XObject", "UbI"), Held(3, "XObject", "UbI")), "the picture is there once");
        Equal(3, FontPrograms(target.ToArray()).Count, "fonts in the file:");
        // Poppler does not follow a reference to a reference in resources: it reads none of the fonts of the chain,
        // also when everything was drawn before the first import.
        if (IndependentReader.Name is null || objects == "chain") return;
        string all = IndependentReader.TextOf(target.ToArray());
        foreach (string text in new[] { "drawn since", "on the other page", "and later still" }) Assert.Contains(text, all);
    }

    /// <summary>The same when all pages come in every call: nothing is taken out of their list then, and its copy is used again as long as nothing changed.</summary>
    [Theory, InlineData("direct"), InlineData("resources"), InlineData("kinds"), InlineData("both"), InlineData("chain")]
    public static void WhatWasDrawnBetweenImportsOfAllPagesComes(string objects)
    {
        var source = PdfDocument.Open(File(objects));
        var target = new PdfDocument();
        target.ImportPages(source);
        PdfFontFamily[] fonts = [PdfFontFamily.Arimo, PdfFontFamily.Tinos, PdfFontFamily.Cousine];
        foreach (var font in fonts)
        {
            source.Pages[0].Graphics.DrawString("drawn since", new PdfFont(font.Regular, 12), PdfColor.Black, 20, 60);
            target.ImportPages(source);
            // And as it is, so that the list is known to be as its copy.
            target.ImportPages(source);
        }
        var saved = PdfDocument.Open(target.ToArray(), new PdfOpenOptions { Strict = true });
        for (int i = 0; i <= 2 * fonts.Length; i++) EveryNameLeadsSomewhere(saved.Pages[i * source.Pages.Count], 1 + (i + 1) / 2);
    }

    /// <summary>The first copies of two pages that share their resources, in two calls, from a source that had changed before the first.</summary>
    [Fact]
    public static void ResourcesAreComparedInEveryCall()
    {
        var source = PdfDocument.Open(File("both"));
        source.Pages[0].Graphics.DrawString("before", new PdfFont(PdfFontFamily.Arimo.Regular, 12), PdfColor.Black, 20, 60);
        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);
        source.Pages[1].Graphics.DrawString("between", new PdfFont(PdfFontFamily.Tinos.Regular, 12), PdfColor.Black, 20, 60);
        target.ImportPages(source, 1, 1);
        var saved = RoundTrip(target);
        for (int i = 0; i < 2; i++) EveryNameLeadsSomewhere(saved.Pages[i], 2);
    }

    /// <summary>
    /// 300 pages that share their resources, all of them in each of three calls. The lists are compared once, and again only after
    /// an object of the source was asked for: each time cost the square of the pages. As it was opened, never, and not
    /// for a page in a call of its own, which gets a list of what it uses.
    /// </summary>
    [Fact]
    public static void AListIsComparedOnceForAStateOfTheSource()
    {
        const int pages = 300;
        byte[] file = RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R>>", $"<</Type /Pages /Count {pages} /Kids [{string.Concat(Enumerable.Range(6, pages).Select(i => $"{i} 0 R "))}]>>",
            "<</Font 4 0 R>>", $"<<{string.Concat(Enumerable.Range(0, pages).Select(i => $"/F{i} <</Type /Font /Subtype /Type1 /BaseFont /Helvetica>> "))}>>", RawPdf.Stream("", "BT ET"u8.ToArray()),
            .. Enumerable.Repeat("<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Contents 5 0 R /Resources 3 0 R>>", pages)]);
        int Compared(Action<PdfDocument, int> before, bool each = false)
        {
            var source = PdfDocument.Open(file);
            var target = new PdfDocument();
            for (int i = 0; i < (each ? pages : 3); i++)
            {
                before(source, i);
                if (each) target.ImportPages(source, i, 1); else target.ImportPages(source);
            }
            True(source.ListsCounted <= 1, $"the lists of all pages were counted {source.ListsCounted} times");
            return source.ListsCompared;
        }
        Equal(0, Compared((_, _) => { }), "of a source as it was opened:");
        Equal(2, Compared((source, i) => { if (i == 0) _ = source.Catalog; }), "of one that was touched before the first call:");
        Equal(0, Compared((source, i) => { if (i == 0) _ = source.Catalog; }, each: true), "with a page in each call:");
        var font = new PdfFont(PdfFontFamily.Arimo.Regular, 12);
        // The first drawing adds the font to the list, so that the next call compares, and copies, the list and what names it.
        int drawn = Compared((source, i) => source.Pages[i].Graphics.DrawString("x", font, PdfColor.Black, 20, 60), each: true);
        True(drawn <= 6, $"with the same font drawn on every page, lists were compared {drawn} times");
        drawn = Compared((source, i) => source.Pages[i].Graphics.DrawString("x", font, PdfColor.Black, 20, 60));
        True(drawn is > 0 and <= 6, $"with it drawn on a page before each call for all, lists were compared {drawn} times");
    }

    /// <summary>What a program changes in a list that it asked for long ago is seen as well, and so is what it took out of the copy.</summary>
    [Fact]
    public static void AListThatAProgramHoldsIsSeenToChange()
    {
        var source = PdfDocument.Open(File("both"));
        var fonts = source.Pages[0].Dictionary.GetDict("Resources")!.GetDict("Font")!;
        var target = new PdfDocument();
        PdfDictionary Import(int page)
        {
            target.ImportPages(source, page, 1);
            return target.Pages[^1].Dictionary.GetDict("Resources")!.GetDict("Font")!;
        }
        Import(0);
        var shared = Import(1);
        fonts["F1"] = new PdfRef(new PdfDictionary { ["Marker"] = new PdfName("Other") });
        var other = Import(1);
        Equal("Other", other.GetDict("F1")!.GetName("Marker"));
        True(!ReferenceEquals(shared, other) && shared.GetDict("F1")!.GetName("Marker") is null, "the copy that was there stays as it is");
        True(ReferenceEquals(other, Import(0)), "without a change it is shared");
        other.Remove("F1");
        True(Import(0).ContainsKey("F1"), "what was taken out of a copy is in the next");
    }

    /// <summary>Every kind of resources, each through what a program does with the objects of a file: something more, and something else under a name that is there.</summary>
    [Theory, InlineData("resources"), InlineData("kinds"), InlineData("both"), InlineData("chain")]
    public static void EachKindOfResourcesIsComparedWithItsCopy(string objects)
    {
        foreach (string kind in Kinds)
            foreach (bool inPlace in new[] { false, true })
            {
                var source = PdfDocument.Open(File(objects));
                var target = new PdfDocument();
                source.Pages[0].Dictionary.GetDict("Resources")!.GetDict(kind)!["Mine"] = new PdfArray(new PdfObject[] { new PdfName("Before"), new PdfDictionary { ["In"] = PdfString.FromText("a") } });
                target.ImportPages(source, 0, 1);
                var held = source.Pages[0].Dictionary.GetDict("Resources")!.GetDict(kind)!;
                if (inPlace) ((PdfDictionary)held.GetArray("Mine")![1])["In"] = PdfString.FromText("b");
                else held["More"] = new PdfRef(new PdfDictionary { ["Marker"] = new PdfName("X") });
                target.ImportPages(source, 0, 1);
                var (first, second) = (target.Pages[0].Dictionary.GetDict("Resources")!.GetDict(kind)!, target.Pages[1].Dictionary.GetDict("Resources")!.GetDict(kind)!);
                string In(PdfDictionary kinds) => ((PdfDictionary)kinds.GetArray("Mine")![1]).GetText("In")!;
                Equal(inPlace ? "a, b" : "a, a", $"{In(first)}, {In(second)}", $"{kind}:");
                True(!first.ContainsKey("More") && second.ContainsKey("More") != inPlace, $"{kind}: what is more is on the second copy only");
            }
    }

    /// <summary>Without a change all copies share the resources as before, also in a source that was asked for its objects, and whatever is drawn on a copy.</summary>
    [Fact]
    public static void ResourcesThatDidNotChangeAreSharedAsBefore()
    {
        foreach (bool touched in new[] { false, true })
        {
            var source = PdfDocument.Open(File("both"));
            var target = new PdfDocument();
            if (touched) _ = source.Catalog;
            target.ImportPages(source);
            target.Pages[0].Graphics.DrawString("on a copy", new PdfFont(PdfFontFamily.Arimo.Regular, 12), PdfColor.Black, 20, 60);
            target.ImportPages(source);
            target.ImportPages(source, 1, 1);
            Equal(1, target.Pages.Select(page => page.Dictionary.GetDict("Resources")!).Distinct(ReferenceEqualityComparer.Instance).Count(), "resources in the document:");
            Equal(1, target.Pages.Select(page => page.Dictionary.GetDict("Resources")!.GetDict("Font")!).Distinct(ReferenceEqualityComparer.Instance).Count(), "lists of fonts:");
        }
    }
}
