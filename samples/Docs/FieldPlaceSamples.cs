using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Objects;

public static class FieldPlaceSamples
{
    public static void WhereAFieldStands()
    {
        #region Sample: WhereAFieldStands
        #pragma warning disable NUXPDF001
        var pdf = PdfDocument.Open("two-places.pdf");
        var field = pdf.Form!["reference"];

        // A greater greatest length.
        field.Dictionary["MaxLen"] = new PdfNumber(20);

        // A field in one place is that place itself. One in several has a dictionary for each beneath it.
        var kids = field.Dictionary.GetArray("Kids");
        foreach (var place in kids is null ? [field.Dictionary] : kids.Select(kid => kid.Resolve()).OfType<PdfDictionary>())
        {
            int number = pdf.Pages.ToList().FindIndex(page =>
                page.Dictionary.GetArray("Annots")?.Any(item => ReferenceEquals(item.Resolve(), place)) ?? false);
            if (number < 0 || place.GetArray("Rect") is not { Count: 4 } rect) continue;
            var area = AsShown(pdf.Pages[number], rect);
            Console.WriteLine(FormattableString.Invariant(
                $"page {number + 1}: {area.X:0} from the left, {area.Y:0} from the top, {area.Width:0} wide, {area.Height:0} high"));

            // The font, its size and its color are one text, of the place, of what is above it, or of the form.
            string? style = null;
            for (var at = place; at is not null && style is null; at = at.GetDict("Parent")) style = at.GetText("DA");
            style ??= pdf.Catalog.GetDict("AcroForm")!.GetText("DA");
            // Another size, here 8 points. With 0 the text gets a size that fits its place.
            if (style is not null) place.SetText("DA", Regex.Replace(style, @"\S+(?=\s+Tf\b)", "8"));
        }

        // After the changes, so that the value is drawn by them.
        field.SetValue("2027-0001-A");
        pdf.Save("two-places-filled.pdf");

        // A rectangle of the file, in points from the top left corner of the page as it is shown.
        static PdfRect AsShown(PdfPage page, PdfArray rect)
        {
            var paper = page.Dictionary.GetArray("MediaBox")!;
            var crop = page.Dictionary.GetArray("CropBox") ?? paper;
            double Low(PdfArray box, int at) => Math.Min(box.Number(at), box.Number(at + 2));
            double High(PdfArray box, int at) => Math.Max(box.Number(at), box.Number(at + 2));
            // How far the rectangle is from each edge of what is shown of the page.
            double left = Low(rect, 0) - Math.Max(Low(paper, 0), Low(crop, 0)), right = Math.Min(High(paper, 0), High(crop, 0)) - High(rect, 0);
            double bottom = Low(rect, 1) - Math.Max(Low(paper, 1), Low(crop, 1)), top = Math.Min(High(paper, 1), High(crop, 1)) - High(rect, 1);
            double width = High(rect, 0) - Low(rect, 0), height = High(rect, 1) - Low(rect, 1);
            return page.Rotation switch
            {
                90 => new PdfRect(bottom, left, height, width),
                180 => new PdfRect(right, bottom, width, height),
                270 => new PdfRect(top, right, height, width),
                _ => new PdfRect(left, top, width, height),
            };
        }
        #endregion
    }
}
