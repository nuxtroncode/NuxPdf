using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;

/// <summary>
/// NUXPDF-90. Documents with different settings, made at the same time on threads that each have a culture of
/// their own, are byte for byte what each one is when it is made alone. A setting that leaked from one document
/// into another through something they share, or a number written by the rules of a culture, would show here.
/// </summary>
public static partial class ConcurrencyTests
{
    /// <summary>How many kinds of document <see cref="WithSettings"/> makes.</summary>
    private const int Kinds = 12;

    private static readonly string[] Languages = { "en-US", "de-DE", "tr-TR", "ar-SA", "fr-FR", "ja-JP" };

    /// <summary>
    /// A document whose settings are its own: its font, size, language, styles, paper, margins and tagging, how
    /// it is saved, and for some kinds whether it is opened again, strictly or with a limit, before it is saved.
    /// Some kinds are drawn on a page, which lays its text out with the styles every paragraph outside a
    /// document shares. The dates are fixed and the file identifier is made zeros, so that two saves can be
    /// compared byte for byte.
    /// </summary>
    private static byte[] WithSettings(int kind)
    {
        PdfDocument pdf = kind % 4 == 3 ? Drawing(kind) : Letter(kind).Render();
        if (kind % 3 == 1)
        {
            var options = kind % 2 == 0 ? new PdfOpenOptions { Strict = true } : new PdfOpenOptions { MaxDecodedSize = 4 * 1024 * 1024 };
            pdf = PdfDocument.Open(Dated(pdf).ToArray(), options);
            pdf.Pages[0].Graphics.DrawString(FormattableString.Invariant($"Opened again: {kind} at -2.5"), new PdfFont(PdfFontFace.Courier, 8), PdfColor.Gray, 20, 20);
        }
        pdf.CompressObjects = kind % 5 != 2;
        return ReferenceDocuments.WithoutFileIdentifier(TestOutput.Record(Dated(pdf).ToArray()));
    }

    private static PdfDocument Dated(PdfDocument pdf)
    {
        pdf.Info.CreationDate = ReferenceDocuments.Date;
        pdf.Info.ModificationDate = ReferenceDocuments.Date;
        return pdf;
    }

    private static Document Letter(int kind)
    {
        var doc = new Document
        {
            Title = "Letter " + kind.ToString(Plain),
            Author = "Writer " + kind.ToString(Plain),
            Language = Languages[kind % Languages.Length],
            FontSize = 9 + kind % 4,
            Tagged = kind % 2 == 0,
            Font = (kind % 3) switch { 0 => PdfFontFamily.Arimo, 1 => PdfFontFamily.Tinos, _ => PdfFontFamily.Times },
        };
        // Changes to the styles that every document starts with: they must stay in this document.
        doc.Styles.Normal.SpaceAfter = 2 + kind;
        doc.Styles.Heading1.FontSize = 14 + kind;
        doc.Styles.Heading2.Color = kind % 2 == 0 ? PdfColor.Blue : PdfColor.Red;
        doc.Styles.Normal.TabStops.Add(new TabStop(200 + kind * 5));
        var label = doc.Styles.Add("Label");
        label.Bold = kind % 2 == 1;
        label.LeftIndent = kind * 3;

        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = kind % 2 == 0 ? PageSize.A4 : PageSize.Letter, Landscape = kind % 5 == 0, Margins = new Margins(36 + kind * 4) };
        section.Footer.AddParagraph().AddText("Page ").AddPageNumber().AddText(" of ").AddPageCount();
        section.AddHeading("Letter " + kind.ToString(Plain));
        section.AddParagraph("Dear reader, Iİ ıi ß ä, AV To Wa.\tafter a tab", "Label");
        section.AddHeading("Amounts", 2);
        var table = section.AddTable();
        table.AddColumn();
        table.AddColumn(90, TextAlignment.Right);
        table.AddHeaderRow("Item", "Amount");
        for (int row = 1; row <= 20 + kind * 3; row++)
            table.AddRow("Item " + row.ToString(Plain), (-1234.5 * row / (kind + 1)).ToString("0.00", Plain));
        return doc;
    }

    private static PdfDocument Drawing(int kind)
    {
        var pdf = new PdfDocument { Language = Languages[kind % Languages.Length] };
        pdf.Info.Title = "Drawing " + kind.ToString(Plain);
        var page = pdf.AddPage(kind % 2 == 0 ? PageSize.A5 : PageSize.Letter);
        var g = page.Graphics;
        // Text laid out in a box is a paragraph that is in no document.
        g.DrawText(string.Concat(Enumerable.Repeat("Wrapped text in a box, AV To Wa. ", 4 + kind)), new PdfFont(PdfFontFamily.Arimo.Regular, 9 + kind % 3), PdfColor.Black,
            new PdfRect(30, 40, 250, 300), kind % 2 == 0 ? TextAlignment.Justify : TextAlignment.Left);
        g.DrawString("At a fraction: 0.125", new PdfFont(PdfFontFace.Helvetica, 10.5), PdfColor.FromGray(0.25), 30.125, 360.75);
        g.DrawLine(new PdfPen(PdfColor.Red, 0.75), -3.25, 380, 200.5, 380);
        return pdf;
    }

    [Fact]
    public static void DocumentsWithTheirOwnSettingsMadeAtOnceUnderManyCulturesAreTheBytesOfEachMadeAlone()
    {
        string[] cultures = { "tr-TR", "de-DE", "ar-SA", "fa-IR", "th-TH", "sv-SE", "hi-IN", "", "fr-FR", "ja-JP", "he-IL", "nb-NO", "ru-RU", "pl-PL", "fi-FI", "en-US" };
        // The threads first, so that whatever the shared fonts load on first use, they load while the threads run.
        var made = Together(cultures.Length, thread =>
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultures[thread]);
            return Enumerable.Range(0, 3).Select(turn => (thread + turn * 5) % Kinds).Select(kind => (Kind: kind, File: WithSettings(kind))).ToArray();
        });

        var alone = new byte[Kinds][];
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            for (int kind = 0; kind < Kinds; kind++) alone[kind] = WithSettings(kind);
        }
        finally { CultureInfo.CurrentCulture = before; }

        var compared = new HashSet<int>();
        for (int thread = 0; thread < cultures.Length; thread++)
            foreach (var (kind, file) in made[thread])
            {
                compared.Add(kind);
                string culture = cultures[thread].Length == 0 ? "the invariant culture" : cultures[thread];
                Assert.True(file.AsSpan().SequenceEqual(alone[kind]),
                    $"Document {kind}, made on thread {thread} under {culture}, is not what it is made alone. {ReferenceDocuments.FirstDifference(alone[kind], file)}");
            }
        Assert.Equal(Kinds, compared.Count);
        // The kinds really differ: otherwise the comparison would prove little.
        Assert.Equal(Kinds, alone.Select(Convert.ToHexString).Distinct().Count());
        // And a document made again after all this is the same once more: nothing the threads did stayed behind.
        Assert.True(WithSettings(5).AsSpan().SequenceEqual(alone[5]), "document 5, made again at the end");
    }
}
