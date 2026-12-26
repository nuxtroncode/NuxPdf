using System.Diagnostics;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

public static class RtfCostTests
{
    /// <summary>The list of colours was searched from its start for every run: 13 seconds (NUXPDF-173). Now 0.3.</summary>
    [Fact]
    public static void AColorOfItsOwnForEachOfManyRunsIsFoundAtOnce()
    {
        const int runs = 200_000;
        var doc = new Document();
        var paragraph = doc.AddSection().AddParagraph();
        for (int i = 0; i < runs; i++) paragraph.AddText("x", new TextStyle { Color = PdfColor.FromRgb((byte)(i >> 16), (byte)(i >> 8), (byte)i) });
        var watch = Stopwatch.StartNew();
        string rtf = doc.ToRtf();
        double seconds = watch.Elapsed.TotalSeconds;

        // Black is the first in the list: it is that of the document's text.
        // From a certain number on, near colours share one, as RTF cannot number so many.
        const int exact = 28_670;
        True(Regex.Matches(rtf, @"\\red\d").Count is >= exact and <= 32_766, "colours in the list");
        var numbers = Regex.Matches(rtf, @"\\cf(\d+) x").Select(match => int.Parse(match.Groups[1].Value)).ToList();
        Equal(runs, numbers.Count);
        True(numbers.Take(exact).SequenceEqual(Enumerable.Range(1, exact)), "each of the first runs has its own colour");
        InTime(seconds < 4, $"{runs:N0} runs with a colour each took {seconds:0.0} s");
    }

    /// <summary>The list of fonts was searched in the same way.</summary>
    [Fact]
    public static void AFontOfItsOwnForEachOfManyRunsIsFoundAtOnce()
    {
        const int runs = 60_000;
        var doc = new Document();
        var paragraph = doc.AddSection().AddParagraph();
        for (int i = 0; i < runs; i++) paragraph.AddText("x", new TextStyle { Font = new PdfFontFamily(PdfFontFamily.Helvetica.Regular) { Name = "Font number " + i } });
        var watch = Stopwatch.StartNew();
        string rtf = doc.ToRtf();
        double seconds = watch.Elapsed.TotalSeconds;

        // The first in the list is the font of the document's text.
        Equal(runs, Regex.Matches(rtf, @"\\fnil Font number \d+;").Count, "fonts in the list");
        var numbers = Regex.Matches(rtf, @"\\f(\d+)\\fs\d+\\cf\d+ x").Select(match => int.Parse(match.Groups[1].Value)).ToList();
        True(numbers.SequenceEqual(Enumerable.Range(1, runs)), "each run has its own font");
        InTime(seconds < 2, $"{runs:N0} runs with a font each took {seconds:0.0} s");
    }
}
