using System.IO.Compression;
using NuxPdf;
using NuxPdf.Imaging;
using Xunit;

internal static partial class IndependentReader
{
    /// <summary>
    /// A page as Apache PDFBox draws it, read back with the library's own PNG reader. Only PDFBox draws pages:
    /// with pdftotext alone the calling test is skipped, and where <see cref="IsRequired"/> it fails.
    /// </summary>
    /// <param name="page">The page number, from 1.</param>
    /// <param name="dpi">Pixels to an inch; at 72 a pixel is a point.</param>
    /// <exception cref="IndependentReaderException">PDFBox could not draw the page.</exception>
    public static RenderedPage Render(byte[] pdf, int page = 1, int dpi = 72) => Draw(pdf, page, page, dpi)[0];

    /// <summary>All pages of a file, as <see cref="Render"/> gives one: starting PDFBox is most of what a page costs.</summary>
    public static IReadOnlyList<RenderedPage> RenderAll(byte[] pdf, int dpi = 72) => Draw(pdf, 1, PdfDocument.Open(pdf).Pages.Count, dpi);

    private static List<RenderedPage> Draw(byte[] pdf, int first, int last, int dpi)
    {
        var tool = Found.Value;
        if (tool?.Jar is null)
        {
            string why = "Drawing a page needs Apache PDFBox: set " + JarVariable + " to the path of its pdfbox-app jar.";
            if (IsRequired) Assert.Fail(why + " " + RequiredVariable + " is set, so this is a failure and not a skip.");
            Assert.Skip(why);
        }
        var opened = PdfDocument.Open(pdf);
        string folder = Path.Combine(Path.GetTempPath(), "nuxpdf-render-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string input = Path.Combine(folder, "in.pdf"), prefix = Path.Combine(folder, "page");
            File.WriteAllBytes(input, pdf);
            // https://pdfbox.apache.org/3.0/commandline.html, "Render a PDF document". The file is named <prefix>-<page>.png.
            var start = new System.Diagnostics.ProcessStartInfo(tool.Program)
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            };
            foreach (string argument in new[] { "-jar", tool.Jar, "render", "-i=" + input, "-format=png", "-dpi=" + dpi, "-startPage=" + first, "-endPage=" + last, "-prefix=" + prefix })
                start.ArgumentList.Add(argument);
            var (exitCode, messages) = Run(start, TimeSpan.FromSeconds(120));
            var drawn = new List<RenderedPage>();
            for (int page = first; page <= last; page++)
            {
                string output = prefix + "-" + page + ".png";
                if (exitCode != 0 || !File.Exists(output)) throw new IndependentReaderException(tool.Name, exitCode, messages.Trim());
                // Since NUXPDF-68 what the reader gives may be the file's own data, rows with their filters, so the
                // samples are taken as a PDF holds the picture: unfiltered, and of 8 bits.
                byte[] file = File.ReadAllBytes(output);
                var picture = PngReader.Read(file, PdfImageOptions.Default);
                byte[] samples = HostileImageTests.Stored(PdfImage.FromBytes(file)).Samples;
                var box = opened.Pages[page - 1].Box;
                drawn.Add(new RenderedPage(picture.Width, picture.Height, picture.Gray ? 1 : 3, samples, dpi / 72.0,
                    opened.Pages[page - 1].Rotation, box.X, box.Y, box.Width, box.Height));
            }
            return drawn;
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}

/// <summary>A rectangle in the points of a page, as a PDF gives one: from the lower left corner (X0, Y0) to the upper right.</summary>
internal readonly record struct Area(double X0, double Y0, double X1, double Y1)
{
    public double Width => X1 - X0;
    public double Height => Y1 - Y0;
    public bool Holds(Area other, double slack = 0) =>
        other.X0 >= X0 - slack && other.Y0 >= Y0 - slack && other.X1 <= X1 + slack && other.Y1 <= Y1 + slack;
    public override string ToString() => FormattableString.Invariant($"[{X0:0.#} {Y0:0.#} {X1:0.#} {Y1:0.#}]");
}

/// <summary>The ink of an area: how many pixels are not white, the smallest area that holds them all, and their mean colour.</summary>
internal sealed record Ink(int Pixels, Area? Bounds, (double R, double G, double B) Mean);

/// <summary>
/// A page drawn by PDFBox, and where on it there is ink: a pixel that is not white. Places are in the page's own
/// points, from the lower left corner of its media box before the page is turned, which is where a widget's
/// /Rect is; the page's /Rotate is undone, so a turned page is asked about in the same points as one that is not.
/// </summary>
internal sealed class RenderedPage(int width, int height, int channels, byte[] samples, double scale, int rotation, double left, double bottom, double pageWidth, double pageHeight)
{
    /// <summary>A pixel lighter than this in every channel counts as white: anti-aliasing leaves a faint edge.</summary>
    public const int White = 245;

    public int Width => width;
    public int Height => height;

    /// <summary>The same picture read as if the page were turned by another angle: how the tests show that the angle counts.</summary>
    public RenderedPage ReadAsTurned(int other) => new(width, height, channels, samples, scale, other, left, bottom, pageWidth, pageHeight);

    /// <summary>The colour of the pixel at a column and a row of the picture, from its top left corner.</summary>
    public (byte R, byte G, byte B) Pixel(int column, int row)
    {
        int at = (row * width + column) * channels;
        return channels == 1 ? (samples[at], samples[at], samples[at]) : (samples[at], samples[at + 1], samples[at + 2]);
    }

    /// <summary>Where a point of the page is in the picture, in pixels from its top left corner.</summary>
    public (double Column, double Row) ToPixels(double x, double y)
    {
        x -= left; y -= bottom;
        var (c, r) = rotation switch
        {
            90 => (y, x),
            180 => (pageWidth - x, y),
            270 => (pageHeight - y, pageWidth - x),
            _ => (x, pageHeight - y),
        };
        return (c * scale, r * scale);
    }

    /// <summary>The page's point at the top left corner of a pixel; the inverse of <see cref="ToPixels"/>.</summary>
    private (double X, double Y) ToPoints(double column, double row)
    {
        double c = column / scale, r = row / scale;
        var (x, y) = rotation switch
        {
            90 => (r, c),
            180 => (pageWidth - c, r),
            270 => (pageWidth - r, pageHeight - c),
            _ => (c, pageHeight - r),
        };
        return (x + left, y + bottom);
    }

    /// <summary>The ink inside an area of the page; the whole page when none is given.</summary>
    public Ink InkIn(Area? area = null) => Count(area, inside: true);

    /// <summary>The ink everywhere on the page but inside an area.</summary>
    public Ink InkOutside(Area area) => Count(area, inside: false);

    private Ink Count(Area? area, bool inside)
    {
        int pixels = 0;
        double r = 0, g = 0, b = 0, x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        for (int row = 0; row < height; row++)
            for (int column = 0; column < width; column++)
            {
                var p = Pixel(column, row);
                if (p.R >= White && p.G >= White && p.B >= White) continue;
                // The pixel's centre decides on which side of the area's edge it is; its corners make the bounds.
                var (cx, cy) = ToPoints(column + 0.5, row + 0.5);
                bool within = area is not { } a || cx >= a.X0 && cx <= a.X1 && cy >= a.Y0 && cy <= a.Y1;
                if (within != inside) continue;
                pixels++;
                r += p.R; g += p.G; b += p.B;
                foreach (var (dc, dr) in new[] { (0, 0), (1, 1) })
                {
                    var (x, y) = ToPoints(column + dc, row + dr);
                    x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                }
            }
        return pixels == 0 ? new Ink(0, null, (255, 255, 255)) : new Ink(pixels, new Area(x0, y0, x1, y1), (r / pixels, g / pixels, b / pixels));
    }
}
