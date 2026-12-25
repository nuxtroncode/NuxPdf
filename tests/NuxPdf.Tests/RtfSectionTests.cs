using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// What one section of an RTF file takes over from the one before it (NUXPDF-148). By the RTF specification a section
/// that defines no header shows the header of the section before it, and so with the footer. In the PDF it has none.
/// </summary>
public static class RtfSectionTests
{
    // An empty header or footer: a paragraph, as the specification asks for one, without text and a point high.
    private const string Empty = "\\pard\\plain\\sb0\\sa0\\sl-20\\slmult0\\fs2\\par\n";

    /// <summary>The sections of a file as they are written, from their \sectd to the next \sect.</summary>
    private static string[] SectionsOf(string rtf) =>
        Regex.Split(rtf, @"\\sect(?![a-z])").Select(part => part[part.IndexOf("\\sectd", StringComparison.Ordinal)..]).ToArray();

    /// <summary>What the header or the footer group of a section holds, or null when the section has no such group.</summary>
    private static string? GroupIn(string section, string word)
    {
        int start = section.IndexOf("{\\" + word + " ", StringComparison.Ordinal);
        if (start < 0) return null;
        int depth = 0;
        for (int i = start; i < section.Length; i++)
        {
            if (section[i] == '\\') i++;
            else if (section[i] == '{') depth++;
            else if (section[i] == '}' && --depth == 0) return section[(start + word.Length + 3)..i];
        }
        throw new InvalidOperationException("The group is not closed.");
    }

    /// <summary>What a reader of the file shows in each section: its own group, or else that of the section before it.</summary>
    private static List<string?> Shown(string rtf, string word)
    {
        var shown = new List<string?>();
        foreach (string section in SectionsOf(rtf)) shown.Add(GroupIn(section, word) ?? shown.LastOrDefault());
        return shown;
    }

    private static int Distance(string section, string word) => int.Parse(Regex.Match(section, @"\\" + word + @"(\d+)").Groups[1].Value);

    // One character for each section: H has a header, F a footer, B both, - neither.
    private static Document Sections(string sections)
    {
        var doc = new Document();
        for (int i = 0; i < sections.Length; i++)
        {
            var section = doc.AddSection();
            if (sections[i] is 'H' or 'B') section.Header.AddParagraph($"header{i}");
            if (sections[i] is 'F' or 'B') section.Footer.AddParagraph($"footer{i}");
            section.AddParagraph($"text{i}");
        }
        return doc;
    }

    private static void EachSectionShowsItsOwn(string sections)
    {
        string rtf = Sections(sections).ToRtf();
        Equal(sections.Length, SectionsOf(rtf).Length, "sections in the file");
        foreach (var (word, letter) in new[] { ("header", 'H'), ("footer", 'F') })
        {
            var shown = Shown(rtf, word);
            for (int i = 0; i < sections.Length; i++)
            {
                if (sections[i] == letter || sections[i] == 'B')
                    True(shown[i]!.Contains(word + i) && Regex.Matches(shown[i]!, word + @"\d").Count == 1, $"{sections}: section {i} shows its own {word}");
                else
                    True(shown[i] is null or Empty, $"{sections}: section {i} shows no {word}, and not \"{shown[i]}\"");
            }
        }
    }

    [Theory]
    [InlineData("H-")]
    [InlineData("-H")]
    [InlineData("H-H")]
    [InlineData("F-")]
    [InlineData("-F")]
    [InlineData("F-F")]
    [InlineData("B-")]
    [InlineData("-B")]
    [InlineData("B-B")]
    [InlineData("HF")]
    [InlineData("FH")]
    [InlineData("B--")]
    public static void ASectionDoesNotShowTheHeaderOrFooterOfTheOneBefore(string sections) => EachSectionShowsItsOwn(sections);

    [Fact]
    public static void EverySectionShowsItsOwnHeaderAndFooterInEveryOrderOfFour()
    {
        const string kinds = "-HFB";
        for (int n = 0; n < 256; n++)
            EachSectionShowsItsOwn(string.Concat(kinds[n & 3], kinds[n >> 2 & 3], kinds[n >> 4 & 3], kinds[n >> 6]));
    }

    [Theory]
    [InlineData("-")]
    [InlineData("---")]
    [InlineData("B")]
    [InlineData("BBB")]
    [InlineData("HHH")]
    [InlineData("-HH")]
    [InlineData("-FF")]
    [InlineData("--B")]
    public static void NothingIsAddedWhereNoHeaderOrFooterGoesOn(string sections)
    {
        string rtf = Sections(sections).ToRtf();
        Equal(sections.Count(c => c is 'H' or 'B'), Regex.Matches(rtf, @"\{\\header ").Count, "headers");
        Equal(sections.Count(c => c is 'F' or 'B'), Regex.Matches(rtf, @"\{\\footer ").Count, "footers");
        True(!rtf.Contains(Empty), "no empty one");
        Equal(sections.Length, Regex.Matches(rtf, @"\\headery720\\footery720\n").Count, "the distances are as they are set");
    }

    [Fact]
    public static void ATableAndAPictureInAHeaderEndWithTheirSection()
    {
        var doc = new Document();
        var first = doc.AddSection();
        first.Header.AddTable().AddRow("Smith", "confidential");
        first.Header.AddImage(PdfImage.FromFile(Asset("logo.png")), 40);
        first.Footer.AddImage(PdfImage.FromFile(Asset("logo.png")), 40);
        first.AddParagraph("To Smith");
        doc.AddSection().AddParagraph("To Jones");
        var third = doc.AddSection();
        third.Header.AddTable().AddRow("Brown");
        third.AddParagraph("To Brown");

        string rtf = doc.ToRtf();
        var headers = Shown(rtf, "header");
        var footers = Shown(rtf, "footer");
        True(headers[0]!.Contains("Smith") && headers[0]!.Contains("\\row") && headers[0]!.Contains("\\pngblip"), "the first header is whole");
        True(footers[0]!.Contains("\\pngblip"), "the first footer is whole");
        Equal(Empty, headers[1], "the header of the second section");
        Equal(Empty, footers[1], "the footer of the second section");
        True(headers[2]!.Contains("Brown") && !headers[2]!.Contains("Smith"), "the third header is its own");
        Equal(Empty, footers[2], "the footer of the third section");
    }

    /// <summary>A table without rows or columns, or a frame without content, writes nothing. A group without a paragraph is no header.</summary>
    [Fact]
    public static void AHeaderOfWhichNothingIsWrittenEndsTheOneBeforeToo()
    {
        var doc = Sections("B-");
        doc.Sections[1].Header.AddTable();
        doc.Sections[1].Footer.AddTextFrame(0, 0, 100);
        string rtf = doc.ToRtf();
        Equal(Empty, Shown(rtf, "header")[1], "the header");
        Equal(Empty, Shown(rtf, "footer")[1], "the footer");
        Equal(2, Regex.Matches(rtf, @"\{\\header ").Count, "one header for each section");
        Equal(2, Regex.Matches(rtf, @"\{\\footer ").Count, "one footer for each section");
    }

    /// <summary>Where no header goes on, a group in which nothing is written stays as it was, and nothing is added.</summary>
    [Fact]
    public static void AHeaderOfWhichNothingIsWrittenIsAsBeforeWhereNoneGoesOn()
    {
        var doc = Sections("--");
        doc.Sections[0].Header.AddTextFrame(0, 0, 100);
        doc.Sections[1].Footer.AddTable();
        var sections = SectionsOf(doc.ToRtf());
        Equal("", GroupIn(sections[0], "header"), "the header of the first section");
        Equal(null, GroupIn(sections[0], "footer"), "the footer of the first section");
        Equal(null, GroupIn(sections[1], "header"), "the header of the second section");
        Equal("", GroupIn(sections[1], "footer"), "the footer of the second section");
        foreach (string section in sections)
        {
            Equal(720, Distance(section, "headery"), "the distance of the header");
            Equal(720, Distance(section, "footery"), "the distance of the footer");
        }
    }

    /// <summary>
    /// An empty header goes on as any other does. Each section has its own all the same, because its distance goes by
    /// the margins of that section.
    /// </summary>
    [Fact]
    public static void AnEmptyOneIsWrittenInEverySectionAfterAHeaderAndStaysInsideItsMargin()
    {
        var doc = Sections("B--");
        doc.Sections[2].PageSetup = new PageSetup { Margins = new Margins(20, 72, 10, 72), HeaderDistance = 36, FooterDistance = 36 };
        var sections = SectionsOf(doc.ToRtf());
        foreach (string section in sections[1..])
        {
            Equal(Empty, GroupIn(section, "header"), "the header");
            Equal(Empty, GroupIn(section, "footer"), "the footer");
        }
        Equal(380, Distance(sections[2], "headery"), "the distance of the third header");
        Equal(180, Distance(sections[2], "footery"), "the distance of the third footer");
    }

    /// <summary>A word processor may move the text for a header that reaches beyond the margin, so an empty one stays inside a margin of a point or more.</summary>
    [Theory]
    [InlineData(72, 60, 36, 36, 36)]
    [InlineData(36, 60, 36, 35, 36)]
    [InlineData(60, 36, 36, 36, 35)]
    [InlineData(20, 10, 36, 19, 9)]
    [InlineData(0, 0, 36, 0, 0)]
    public static void AnEmptyHeaderOrFooterStaysInsideItsMargin(double top, double bottom, double distance, double header, double footer)
    {
        var doc = Sections("B-B");
        doc.PageSetup = new PageSetup { Margins = new Margins(top, 72, bottom, 72), HeaderDistance = distance, FooterDistance = distance };
        var sections = SectionsOf(doc.ToRtf());
        foreach (var (word, empty) in new[] { ("headery", header), ("footery", footer) })
        {
            Equal((int)(distance * 20), Distance(sections[0], word), "the distance of the first section");
            Equal((int)(empty * 20), Distance(sections[1], word), "the distance of the empty one");
            Equal((int)(distance * 20), Distance(sections[2], word), "the distance of the third section");
        }
    }

    /// <summary>Everything else that is set for a section is written with each, after \sectd, which sets the rest back.</summary>
    [Fact]
    public static void APageSetupDoesNotGoOnIntoTheNextSection()
    {
        var doc = Sections("---");
        doc.Sections[0].PageSetup = new PageSetup { Size = PageSize.A4, Landscape = true, Margins = new Margins(10, 20, 30, 40), HeaderDistance = 5, FooterDistance = 6 };
        var sections = SectionsOf(doc.ToRtf());
        True(sections[0].StartsWith("\\sectd\\sbkpage\\pgwsxn16838\\pghsxn11906\\lndscpsxn\\marglsxn800\\margrsxn400\\margtsxn200\\margbsxn600\\headery100\\footery120\n"), "the first section: " + sections[0][..150]);
        foreach (string section in sections[1..])
            True(section.StartsWith("\\sectd\\sbkpage\\pgwsxn12240\\pghsxn15840\\marglsxn1440\\margrsxn1440\\margtsxn1440\\margbsxn1440\\headery720\\footery720\n"), "a later section: " + section[..150]);
    }
}
