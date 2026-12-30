using NuxPdf;
using NuxPdf.Barcodes;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>GS1-128 and GS1 QR Codes read back by ZXing and ZBar (NUXPDF-251): see <see cref="CodeReader"/>.</summary>
public static class Gs1ReadBackTests
{
    /// <summary>GS1 content of all kinds: the usual labels, and random identifiers with random values, in any order.</summary>
    internal static List<string> Contents(int count, int seed, int most)
    {
        var random = new Random(seed);
        var all = new List<string>
        {
            Gs1Tests.Product, Gs1Tests.Trade, Gs1Tests.Pallet, "(01)09521234000129(17)271231(10)A1234", "(10)A1234(17)271231(01)09521234000129", "(10)50%OFF(21)%", "(10)12345(21)67890",
        };
        const string signs = "!\"%&'*+,-./:;<=>?_abcxyzABCXYZ0123456789";
        while (all.Count < count)
        {
            string text = "";
            foreach (string identifier in new[] { "01", "10", "11", "21", "37", "240", "3103", "400", "415", "8020" }.OrderBy(_ => random.Next()).Take(random.Next(1, 5)))
            {
                string Any(string of, int length) => string.Concat(Enumerable.Range(0, length).Select(_ => of[random.Next(of.Length)]));
                string Checked(int length)
                {
                    string digits = Any("0123456789", length - 1);
                    return digits + (10 - digits.Reverse().Select((digit, i) => (digit - '0') * (i % 2 == 0 ? 3 : 1)).Sum() % 10) % 10;
                }
                text += $"({identifier})" + identifier switch
                {
                    "01" => Checked(14), "415" => Checked(13), "11" => $"{random.Next(100):00}{random.Next(1, 13):00}{random.Next(0, 29):00}", "37" => Any("0123456789", random.Next(1, 9)), "3103" => Any("0123456789", 6),
                    _ => Any(random.Next(3) switch { 0 => "0123456789", 1 => "ABCDEFGHIJ0123456789", _ => signs }, random.Next(1, 21)),
                };
            }
            if (Gs1Text.Read(text, "text").Length <= most) all.Add(text);
        }
        return all;
    }

    private static readonly Lazy<(List<string> Bars, List<string> Squares, List<CodeReader.Code?> Read, List<byte[]> Pictures, int Each)> Many = new(() =>
    {
        List<string> bars = Contents(100, 251, 48), squares = Contents(100, 2510, 200);
        var pdf = new PdfDocument();
        foreach (string text in bars)
        {
            double width = 4 * 72 / 203.0 * new BarcodeBlock(text, BarcodeType.Gs1_128).Bars.Width;
            pdf.AddPage(new PageSize(width, 80)).Graphics.DrawBarcode(text, BarcodeType.Gs1_128, 0, 0, width, 80);
        }
        for (int i = 0; i < squares.Count; i++)
        {
            var level = (QrErrorCorrection)(i % 4);
            double width = 1.92 * (new QrCodeBlock(squares[i], level, gs1: true).Code.Size + 8);
            pdf.AddPage(new PageSize(width, width)).Graphics.DrawQrCode(squares[i], 0, 0, width, level, gs1: true);
        }
        Equal(0, pdf.Warnings.Count, "warnings;");
        byte[] file = TestOutput.Record(pdf.ToArray());
        var places = new List<CodeReader.Place>();
        foreach (var (dots, smooth) in new[] { (203, false), (300, false), (150, true) })
            for (int i = 0; i < pdf.Pages.Count; i++) places.Add(new(file, i + 1, Dpi: dots, Smooth: smooth, Gs1: i < bars.Count));
        var pictures = new List<byte[]>();
        return (bars, squares, CodeReader.Read(places, pictures), pictures, pdf.Pages.Count);
    });

    [Fact]
    public static void ZXingReadsThemWithTheirSeparators()
    {
        var (bars, squares, read, _, each) = Many.Value;
        for (int i = 0; i < read.Count; i++)
        {
            int at = i % each;
            string text = at < bars.Count ? bars[at] : squares[at - bars.Count];
            string data = Gs1Text.Read(text, "text"), found = read[i]?.Text ?? "nothing";
            if (at < bars.Count)
            {
                Equal(("CODE_128", "]C1"), (read[i]?.Format, read[i]?.Identifier), $"{text}, picture {i};");
                // ZXing takes the check symbol for one more separator where it is 102, the number that the separator has too.
                var symbols = Bars.SymbolsOf(data, gs1: true);
                if (symbols.Select((symbol, position) => symbol * Math.Max(1, position)).Sum() % 103 == 102) found = found.TrimEnd(Gs1Text.Separator);
                Equal("]C1" + data, found, $"{text}, picture {i};");
            }
            else
            {
                Equal(("QR_CODE", "]Q3"), (read[i]?.Format, read[i]?.Identifier), $"{text}, picture {i};");
                Equal(data, found, $"{text}, picture {i};");
            }
        }
    }

    [Fact]
    public static void ZBarReadsTheSame()
    {
        var (bars, squares, _, pictures, each) = Many.Value;
        var read = CodeReader.ReadWithZBar(pictures[..each]);
        for (int i = 0; i < each; i++) Equal(Gs1Text.Read(i < bars.Count ? bars[i] : squares[i - bars.Count], "text"), read[i], $"code {i};");
    }
}
