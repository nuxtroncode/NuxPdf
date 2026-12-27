using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-75. A row of a table that cells joined from above cover wholly has no cell of its own. The tags have no row for
/// it, which would be a row of no columns (ISO 14289-1, 7.2: every row of a table has the same number of columns), and the
/// cells that cover it are joined over one row fewer.
/// </summary>
public static class RowsCoveredByJoinedCellsTests
{
    private static Document Tables(bool tagged = true)
    {
        var doc = new Document { Font = PdfFontFamily.Cousine, FontSize = 10, Tagged = tagged };
        var section = doc.AddSection();

        var table = section.AddTable();
        table.AddColumn(100);
        table.AddColumn(100);
        table.HeaderRowCount = 2;
        table.AddRow().AddCell("A", rowSpan: 2);
        table.Rows[0].AddCell("B", rowSpan: 2);
        table.AddRow();
        // Both cells reach over the row beneath, which has none of its own.
        table.AddRow().AddCell("one", rowSpan: 2);
        table.Rows[2].AddCell("two", rowSpan: 2);
        table.AddRow();
        table.AddRow("three", "four");
        // One reaches further than the other: the row that both cover goes, and the next one stays.
        table.AddRow().AddCell("five", rowSpan: 3);
        table.Rows[5].AddCell("six", rowSpan: 2);
        table.AddRow();
        table.AddRow("seven");

        var wide = section.AddTable();
        for (int i = 0; i < 3; i++) wide.AddColumn(60);
        wide.AddRow().AddCell("wide", columnSpan: 2, rowSpan: 3);
        wide.Rows[0].AddCell("c", rowSpan: 3);
        wide.AddRow();
        wide.AddRow();
        wide.AddRow("x", "y", "z");
        return doc;
    }

    [Fact]
    public static void ARowWithoutACellOfItsOwnIsNoRowInTheTags()
    {
        var pdf = PdfDocument.Open(TestOutput.Record(Tables().Render().ToArray()));

        Equal("Document[" +
            "Table[TR[TH[\"A\"] TH[\"B\"]] TR[TD[\"one\"] TD[\"two\"]] TR[TD[\"three\"] TD[\"four\"]] TR[TD(rows 2)[\"five\"] TD[\"six\"]] TR[TD[\"seven\"]]] " +
            "Table[TR[TD(columns 2)[\"wide\"] TD[\"c\"]] TR[TD[\"x\"] TD[\"y\"] TD[\"z\"]]]]", TagTree.Of(pdf));
        // A header cell is still one: what says so stays when the cell is no longer joined with another.
        var header = (NuxPdf.Objects.PdfDictionary)pdf.Catalog.GetDict("StructTreeRoot")!.GetArray("K")![0].Resolve();
        for (int i = 0; i < 3; i++) header = (NuxPdf.Objects.PdfDictionary)header.GetArray("K")![0].Resolve();
        Equal("TH Column", $"{header.GetName("S")} {header.GetDict("A")!.GetName("Scope")}");
        True(!header.GetDict("A")!.ContainsKey("RowSpan"), "the header cell is joined with no other row");
    }

    /// <summary>Only the cells that reach over the row count one row fewer, and not one that ended above it.</summary>
    [Fact]
    public static void ACellThatEndsAboveTheRowKeepsItsRows()
    {
        var doc = new Document { Font = PdfFontFamily.Cousine, FontSize = 10 };
        var table = doc.AddSection().AddTable();
        table.AddColumn(100);
        table.AddColumn(100);
        table.AddRow().AddCell("A", rowSpan: 3);
        table.Rows[0].AddCell("B");
        table.AddRow("C");
        table.AddRow("D");
        table.AddRow().AddCell("E", rowSpan: 2);
        table.Rows[3].AddCell("F", rowSpan: 2);
        table.AddRow();

        Equal("Document[Table[TR[TD(rows 3)[\"A\"] TD[\"B\"]] TR[TD[\"C\"]] TR[TD[\"D\"]] TR[TD[\"E\"] TD[\"F\"]]]]", TagTree.Of(TestOutput.Record(doc.Render().ToArray())));
    }

    [Fact]
    public static void TheTableLooksAsItDoesWithoutTags()
    {
        static string Seen(Document doc)
        {
            var page = PageContent.Of(PdfDocument.Open(doc.Render().ToArray()).Pages[0]);
            return string.Join("\n", page.Texts.Select(t => $"{t.Shown} {t.X:F3} {t.Y:F3}").Concat(page.Lines.Select(l => $"{l.X1:F3} {l.Y1:F3} {l.X2:F3} {l.Y2:F3}")));
        }

        Equal(Seen(Tables(tagged: false)), Seen(Tables()));
    }
}
