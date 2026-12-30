using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-211. The tags of a page that is drawn on another do not come along, and the numbers of its marked content (/MCID) stay behind
/// too: some readers take a number in a form for one of the page, and read the drawn text under the tag of other content.
/// </summary>
public static class DrawnMarksTests
{
    private static readonly PdfFont Plain = new(PdfFontFace.Helvetica, 12);
    private const string Text = "/P <</MCID 0>> BDC BT /F1 12 Tf 10 10 Td (DRAWN) Tj ET EMC";

    /// <summary>Pages with this content each, and with resources. The font is object 4, those that are given are 5 and more.</summary>
    private static byte[] Page(string content, string resources = "", int pages = 1, params string[] more) => RawPdf.Build("/Root 1 0 R",
        ["<</Type /Catalog /Pages 2 0 R>>", $"<</Type /Pages /Count {pages} /Kids [3 0 R {string.Concat(Enumerable.Range(0, pages - 1).Select(i => $"{6 + more.Length + i} 0 R "))}]>>",
         One(content, resources, more.Length), "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>", .. more, RawPdf.Stream("", Encoding.Latin1.GetBytes(content)),
         .. Enumerable.Repeat(One(content, resources, more.Length), pages - 1)]);

    private static string One(string content, string resources, int more) =>
        $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources <</Font <</F1 4 0 R>> {resources}>> /Contents {5 + more} 0 R>>";

    private static string Form(string content, string entries = "", string data = "") =>
        RawPdf.Stream($"/Type /XObject /Subtype /Form /BBox [0 0 200 200] /Resources <</Font <</F1 4 0 R>> {entries}>> {data}", Encoding.Latin1.GetBytes(content));

    private static void Stamp(PdfGraphics g)
    {
        g.BeginMarkedContent(g.Page.Document.Structure.Root.AddChild("P"));
        g.DrawString("STAMP", Plain, PdfColor.Black, 50, 50);
        g.EndMarkedContent();
    }

    /// <summary>The numbers in what a page draws with its forms, each of these once, and in the properties its content is marked with.</summary>
    private static (string OfPage, string InForms, List<PdfStream> Forms) Numbers(PdfPage page)
    {
        var forms = new List<PdfStream>();
        var found = new List<string>();
        void In(PdfDictionary? resources, string content)
        {
            found.AddRange(System.Text.RegularExpressions.Regex.Matches(content, @"/M(C|#43)ID\s*(%.*\n)?\s*(\d+)").Select(match => match.Groups[3].Value));
            foreach (var given in (resources?.GetDict("Properties")?.Entries ?? []).Values) if (given.Resolve() is PdfDictionary dict && dict.Get("MCID") is PdfNumber number) found.Add("property " + number.AsInt);
            foreach (var drawn in (resources?.GetDict("XObject")?.Entries ?? []).Values)
            {
                if (drawn.Resolve() is not PdfStream form || form.Dictionary.GetName("Subtype") != "Form" || forms.Contains(form)) continue;
                forms.Add(form);
                In(form.Dictionary.GetDict("Resources"), Encoding.Latin1.GetString(form.Decode()));
            }
        }
        string own = string.Join(" ", System.Text.RegularExpressions.Regex.Matches(ContentOf(page), @"/MCID (\d+)").Select(match => match.Groups[1].Value));
        In(page.Dictionary.GetDict("Resources"), "");
        return (own, string.Join(" ", found), forms);
    }

    public static TheoryData<string, byte[]> Tagged => new()
    {
        { "in the content", Page(Text) },
        { "decoration, a real number, a comment and a name with a code", Page("/Artifact <</Type /Pagination /MCID 1>> BDC EMC /P <</Lang (en) /MCID 2.0>>BDC EMC /P<</MCID % 7\n3>>BDC EMC /P <</M#43ID 6>> BDC EMC " + Text) },
        { "in properties by name", Page(Text.Replace("<</MCID 0>>", "/M0") + " /P /M1 BDC EMC", "/Properties <</M0 <</MCID 0>> /M1 5 0 R>>", 1, "<</MCID 1 /Lang (en)>>") },
        { "in a form", Page("/X Do", "/XObject <</X 5 0 R>>", 1, Form(Text)) },
        { "in a form in a form, and in its properties", Page(Text + " /X Do", "/XObject <</X 5 0 R>>", 1, Form("/Y Do", "/XObject 7 0 R"), Form("/P /M0 BDC EMC /X Do " + Text, "/XObject <</X 5 0 R>> /Properties <</M0 <</MCID 3>>>>"), "<</Y 6 0 R>>") },
        { "in a form without a list of its own", Page("/X Do", "/XObject <</X 5 0 R /Y 6 0 R>>", 1, RawPdf.Stream("/Subtype /Form /BBox [0 0 200 200]", "/Y Do"u8.ToArray()), Form(Text)) },
        { "in a form that was packed in another way", Page("/X Do", "/XObject <</X 5 0 R>>", 1, RawPdf.Stream($"/Subtype /Form /BBox [0 0 200 200] /Filter [/FlateDecode] /DecodeParms [<</Predictor 12 /Columns {Text.Length}>>]", PdfStream.Create([0, .. Encoding.Latin1.GetBytes(Text)]).RawData.ToArray())) },
        { "beside content that pages share", RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Count 3 /Kids [3 0 R 7 0 R 8 0 R]>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources <</Font <</F1 4 0 R>>>> /Contents [5 0 R 6 0 R 5 0 R]>>", "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>", RawPdf.Stream("", "/P <</MCID 1>> BDC EMC"u8.ToArray()), RawPdf.Stream("", Encoding.Latin1.GetBytes(Text + new string(' ', 5000))), "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources <</Font <</F1 4 0 R>>>> /Contents [5 0 R 6 0 R 5 0 R]>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources <</Font <</F1 4 0 R>>>> /Contents [5 0 R 6 0 R 5 0 R]>>") },
        { "in content that pages share", Page(Text + " " + new string(' ', 5000), pages: 3) },
    };

    /// <summary>Tagged content before the drawn page, after it, and both in one step and in several.</summary>
    [Theory, MemberData(nameof(Tagged))]
    public static void NewTagsShareNoNumberWithADrawnPage(string what, byte[] file)
    {
        foreach (bool same in new[] { false, true })
            foreach (bool steps in new[] { false, true })
            {
                // In strict mode nothing is refused for this.
                var source = PdfDocument.Open(file, new PdfOpenOptions { Strict = true });
                var target = new PdfDocument();
                var drawn = same ? target.ImportPages(source) : source.Pages;
                string before = Numbers(drawn[^1]).ToString();
                var page = target.AddPage(new PageSize(200, 200));
                var g = page.CreateGraphics();
                void Step() { if (steps) { g.Dispose(); g = page.CreateGraphics(); } }
                Stamp(g); Step();
                foreach (var one in drawn) { g.DrawPage(one, 0, 0, 100); Step(); }
                Stamp(g); Step();
                g.DrawPage(drawn[0], 100, 100, 100); Step();
                Stamp(g);
                g.Dispose();
                foreach (var doc in new[] { target, RoundTrip(target) })
                {
                    var (own, inForms, forms) = Numbers(doc.Pages[target.Pages.Count - 1]);
                    Equal("0 1 2", own, what);
                    Equal("", inForms, $"{what}, {(same ? "the same" : "another")} document;");
                    Assert.Contains(forms, form => Encoding.Latin1.GetString(form.Decode()).Contains("(DRAWN)", StringComparison.Ordinal));
                }
                // Beside the imported pages, which have no tags, the new one has some.
                Equal("", string.Join(" ", target.Warnings.Where(warning => !same || warning.Kind != PdfWarningKind.TagsIncomplete)), "warnings");
                Equal(before, Numbers(drawn[^1]).ToString(), "the page that was drawn;");
                if (!same && !steps && IndependentReader.Name is not null) Assert.Contains("DRAWN", IndependentReader.TextOf(target.ToArray()));
            }
    }

    /// <summary>What a mark says besides stays, and every other byte is where it was.</summary>
    [Fact]
    public static void OnlyTheNumberIsTakenOut()
    {
        string Drawn(string content, string resources = "", params string[] more)
        {
            var g = new PdfDocument().AddPage().Graphics;
            g.DrawPage(PdfDocument.Open(Page(content, resources, 1, more)).Pages[0], 0, 0, 100);
            return string.Join("|", Numbers(g.Page).Forms.Select(form => Encoding.Latin1.GetString(form.Decode()).TrimEnd('\n')));
        }
        Equal("/P <</Lang (en)         /E (x)>> BDC EMC", Drawn("/P <</Lang (en) /MCID 12/E (x)>> BDC EMC"));
        Equal("/P <<               >> BDC EMC", Drawn("/P <</MCID 4 /MCID 5>> BDC EMC"));
        Equal("/X Do|/P <<       >> BDC EMC", Drawn("/X Do", "/XObject <</X 5 0 R>>", Form("/P <</MCID 0>> BDC EMC")));
        Equal("/P <</A <</MCID 1>>        >> BDC /Q <<       >> DP EMC", Drawn("/P <</A <</MCID 1>> /MCID 0>> BDC /Q <</MCID 2>> DP EMC"), "only the number of the list itself;");
        Equal("<</MCID 5>> /P <<       >> BDC EMC", Drawn("<</MCID 5>> /P <</MCID 0>> BDC EMC"), "only the list before the operator;");
        // In a string, as a value, of something that is no number, and in the data of a picture.
        foreach (string kept in new[]
                 {
                     "(/P <</MCID 0>> BDC) Tj", "% <</MCID 0>>\nn", "/P <</A /MCID /B 0>> BDC EMC", "/P <</MCID /X>> BDC EMC", "/P <</MCID (0)>> BDC EMC", "/P <</MCID 0x>> BDC EMC", "/MCID 0 Td", "/P <</MCID 3 0 R>> BDC EMC", "/P <</MCID 3 0 R /E (x)>> BDC EMC", "/P <</A [<</MCID 1>>]>> BDC EMC", "/P <</MCID 0>> /Q BDC EMC", "<</MCID 0>> Tj", "[/MCID 0] TJ",
                     "BI /W 32 /H 1 /BPC 8 /CS /G ID \u0001 EI /P <</MCID 0>> BDC EMC abcdef EI",
                 })
        {
            Assert.Contains(kept, Drawn(kept));
            Assert.Contains(kept, Drawn("/X Do", "/XObject <</X 5 0 R>>", Form(kept)));
        }
    }

    /// <summary>A form whose data cannot be read whole is drawn as it is, and so are a pattern and a layer, which are no content with a tag.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void WhatCannotBeReadStaysAsItIs(bool same)
    {
        byte[] packed = PdfStream.Create(Encoding.Latin1.GetBytes(string.Concat(Enumerable.Range(0, 200).Select(i => $"/P <</MCID {i}>> BDC EMC ")))).RawData.ToArray();
        foreach (var (entries, data) in new[] { ("/Filter /FlateDecode", packed[..(packed.Length / 2)]), ("/Filter /None", packed), ("/Filter 5", packed) })
        {
            var source = PdfDocument.Open(Page("/X Do /OC /L BDC EMC", "/XObject <</X 5 0 R>> /Properties <</L 6 0 R>>", 1, RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9] " + entries, data), "<</Type /OCG /Name (L) /MCID 0>>"));
            var target = new PdfDocument();
            var drawn = same ? target.ImportPages(source)[0] : source.Pages[0];
            var g = target.AddPage().Graphics;
            g.DrawPage(drawn, 0, 0, 100);
            var resources = ((PdfStream)g.Page.Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Single().Resolve()).Dictionary.GetDict("Resources")!;
            True(((PdfStream)resources.GetDict("XObject")!.Get("X")!).RawData.Span.SequenceEqual(data), entries);
            Equal(1, Left(target).Count, entries + "; warnings");
            g.DrawPage(drawn, 0, 100, 100);
            target.AddPage().Graphics.DrawPage(source.Pages[0], 0, 0, 100);
            Equal(same ? 2 : 1, Left(target).Count, "once for each document;");
            var again = new PdfDocument();
            again.AddPage().Graphics.DrawPage(drawn, 0, 0, 100);
            Equal(1, Left(again).Count, "and for each that is drawn into;");
            if (same) True(ReferenceEquals(resources.GetDict("Properties")!.Get("L"), drawn.Dictionary.GetDict("Resources")!.GetDict("Properties")!.Get("L")), "the layer is the same");
        }
    }

    private static List<string> Left(PdfDocument doc) =>
        doc.Warnings.Where(warning => warning.Kind == PdfWarningKind.StreamNotDecoded && warning.Message.Contains("/MCID", StringComparison.Ordinal)).Select(warning => warning.Message).ToList();

    /// <summary>What a file packs more than text is unpacked only so far. It is said that numbers stay, also of a file in strict mode, as nothing is wrong with it.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void NumbersThatStayAreToldOf(bool same)
    {
        byte[] marks = PdfStream.Create(Encoding.Latin1.GetBytes(string.Concat(Enumerable.Repeat("/P <</MCID 0>> BDC EMC\n", 1_300_000)))).RawData.ToArray();
        var source = PdfDocument.Open(Page("/A Do /B Do /C Do /D Do", "/XObject <</A 5 0 R /B 6 0 R /C 7 0 R /D 8 0 R>>", 1,
            [.. Enumerable.Repeat(RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9] /Filter /FlateDecode", marks), 4)]), new PdfOpenOptions { Strict = true });
        var target = new PdfDocument();
        var drawn = same ? target.ImportPages(source)[0] : source.Pages[0];
        var g = target.AddPage().Graphics;
        g.DrawPage(drawn, 0, 0, 100);
        Assert.Contains("the forms in it hold more than NuxPdf reads here", Left(target).Single());
        int kept = Numbers(g.Page).Forms.Count(form => form.RawData.Span.SequenceEqual(marks));
        True(kept is > 0 and < 4, $"{kept} forms with numbers");

        // Data of a picture whose end is not certain, and no picture.
        foreach (var (content, told) in new[] { ("BI /W 32 /H 1 /BPC 8 /CS /G ID \u0001 EI /P <</MCID 0>> BDC EMC abcdef EI", 1), ("BI /W 1 /H 1 /BPC 8 /CS /G ID x EI /P <</MCID 0>> BDC EMC", 0), ("(EI /MCID 0) Tj", 0) })
            foreach (byte[] file in new[] { Page(content), Page("/X Do", "/XObject <</X 5 0 R>>", 1, Form(content)) })
            {
                var other = new PdfDocument();
                other.AddPage().Graphics.DrawPage(PdfDocument.Open(file).Pages[0], 0, 0, 100);
                Equal(told, Left(other).Count, content);
            }
    }

    /// <summary>A file in strict mode refuses a form that is damaged, as it did, and the page can be tried again.</summary>
    [Fact]
    public static void AStrictFileRefusesADamagedForm()
    {
        byte[] packed = PdfStream.Create(Encoding.Latin1.GetBytes(string.Concat(Enumerable.Range(0, 200).Select(i => $"/P <</MCID {i}>> BDC EMC ")))).RawData.ToArray();
        var source = PdfDocument.Open(Page("/X Do", "/XObject <</X 5 0 R>>", 1, RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9] /Filter /FlateDecode", packed[..(packed.Length / 2)])), new PdfOpenOptions { Strict = true });
        var target = new PdfDocument();
        var g = target.AddPage().Graphics;
        for (int i = 0; i < 2; i++) Assert.Throws<PdfFormatException>(() => g.DrawPage(source.Pages[0], 0, 0, 100));
        Equal(0, Numbers(g.Page).Forms.Count, "forms");
    }

    [Fact]
    public static void AlsoFromAnEncryptedFileAndInOneThatIsMade()
    {
        var made = PdfDocument.Open(Page(Text + " /X Do /P /M0 BDC EMC", "/XObject <</X 5 0 R>> /Properties <</M0 <</MCID 3 /Lang (en)>>>>", 1, Form(Text)));
        made.Security.Encrypt("user", "owner");
        var source = PdfDocument.Open(made.ToArray(), new PdfOpenOptions { Password = "owner", Strict = true });
        var target = new PdfDocument();
        target.Security.Encrypt("user", "owner");
        using (var g = target.AddPage().CreateGraphics()) { Stamp(g); g.DrawPage(source.Pages[0], 0, 0, 100); }
        var (own, inForms, forms) = Numbers(PdfDocument.Open(target.ToArray(), new PdfOpenOptions { Password = "owner" }).Pages[0]);
        Equal("0, , 2", $"{own}, {inForms}, {forms.Count}");
        True(forms.TrueForAll(form => Encoding.Latin1.GetString(form.Decode()).Contains("(DRAWN)", StringComparison.Ordinal)), "the text");
        // And on a page of the encrypted file itself.
        using (var g = source.AddPage().CreateGraphics()) g.DrawPage(source.Pages[0], 0, 0, 100);
        (_, inForms, forms) = Numbers(PdfDocument.Open(source.ToArray(), new PdfOpenOptions { Password = "owner" }).Pages[1]);
        Equal(", 2, 0", $"{inForms}, {forms.Count}, {source.Warnings.Count}");
    }

    /// <summary>A form that many pages draw has one copy, also in one document, until something in it changes.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void AFormOfManyPagesHasOneCopy(bool same)
    {
        var source = PdfDocument.Open(Page("/X Do", "/XObject 6 0 R", 50, Form("/Y Do", "/XObject <</Y 7 0 R>>"), "<</X 5 0 R>>", Form(Text)));
        var target = new PdfDocument();
        var pages = same ? target.ImportPages(source) : source.Pages;
        var g = target.AddPage().Graphics;
        foreach (var page in pages) g.DrawPage(page, 0, 0, 100);
        var (_, inForms, forms) = Numbers(g.Page);
        Equal("", inForms);
        Equal(50 + 2, forms.Count, "forms");
        if (!same) return;
        var inner = (PdfStream)((PdfStream)pages[1].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Get("X")!).Dictionary.GetDict("Resources")!.GetDict("XObject")!.Get("Y")!;
        inner.RawData = Encoding.Latin1.GetBytes("/P <</MCID 8>> BDC (CHANGED) Tj EMC");
        pages[1].Rotation = 90;
        var h = target.AddPage().Graphics;
        h.DrawPage(pages[1], 0, 0, 100);
        (_, inForms, forms) = Numbers(h.Page);
        Equal("", inForms);
        Assert.Contains("CHANGED", Encoding.Latin1.GetString(forms[^1].Decode()));
    }

    /// <summary>A form that draws itself, and more forms in one another than anything draws.</summary>
    [Fact]
    public static void FormsWithoutAnEnd()
    {
        var chain = Enumerable.Range(0, 3000).Select(i => Form("/X Do " + Text, $"/XObject <</X {5 + (i + 1) % 3000} 0 R>>")).ToArray();
        foreach (var more in new[] { chain, [Form("/X Do " + Text, "/XObject <</X 5 0 R>>")] })
        {
            var target = new PdfDocument();
            var drawn = target.ImportPages(PdfDocument.Open(Page("/X Do", "/XObject <</X 5 0 R>>", 1, more)))[0];
            target.AddPage().Graphics.DrawPage(drawn, 0, 0, 100);
            target.AddPage().Graphics.DrawPage(drawn, 0, 0, 100);
            True(target.ToArray().Length > 0, "saved");
        }
    }
}
