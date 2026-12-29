using System.Diagnostics;
using System.Globalization;
using System.Text;
using Xunit;

/// <summary>
/// Reads QR codes, Data Matrix codes and barcodes back with programs that share no code with NuxPdf, each code with two of them. Apache PDFBox paints the page
/// (<see cref="IndependentReader"/>) and ZXing reads it, on every system; ZBar, which is of another origin, reads the same pictures on Linux, and
/// dmtxread, of another origin again, those of a Data Matrix, which ZBar does not know.
/// </summary>
/// <remarks>
/// CI downloads ZXing, checks it, and names the file in <c>NUXPDF_ZXING_JAR</c>; ZBar is the package zbar-tools and dmtxread the package dmtx-utils. On a machine without them the
/// tests that need them are skipped and say why. On GitHub Actions, and where <see cref="IndependentReader.RequiredVariable"/> is 1,
/// they fail instead. ZBar and dmtxread are asked on Linux only.
/// </remarks>
internal static class CodeReader
{
    /// <summary>Environment variable holding the path of ZXing's <c>core-x.y.z.jar</c>.</summary>
    public const string JarVariable = "NUXPDF_ZXING_JAR";

    /// <summary>One code to read: where it is, in points from the top left corner of the page, or a width of 0 for the whole page.</summary>
    /// <param name="File">A PDF, or a picture.</param>
    /// <param name="Smooth">False for a page as a label printer has it: each dot is black or white.</param>
    /// <param name="Gs1">Whether ZXing gives the separators of a GS1-128, as U+001D, with "]C1" before it all. Without that it leaves them out.</param>
    public sealed record Place(byte[] File, int Page = 1, double X = 0, double Y = 0, double Width = 0, double Height = 0, int Dpi = 300, bool Smooth = true, string Password = "", bool Gs1 = false);

    /// <summary>What ZXing read: the kind of code, its symbology identifier (ISO/IEC 15424) and its text.</summary>
    /// <param name="Corrected">How many errors in it ZXing had to correct, or null for a kind of code that has no correction.</param>
    public sealed record Code(string Format, string Identifier, string Text, int? Corrected);

    /// <summary>Reads each code with ZXing; null for one it cannot read. Skips the calling test when there is no ZXing.</summary>
    /// <param name="pictures">Given a list, it gets the picture that each code was read from, as a PNG file.</param>
    public static List<Code?> Read(IReadOnlyList<Place> places, List<byte[]>? pictures = null)
    {
        const string need = "Reading codes needs ZXing and Apache PDFBox: set " + JarVariable + " to the path of ZXing's core jar, and " + IndependentReader.JarVariable + " to that of the pdfbox-app jar.";
        string? zxing = Environment.GetEnvironmentVariable(JarVariable), pdfBox = Environment.GetEnvironmentVariable(IndependentReader.JarVariable);
        if (string.IsNullOrEmpty(zxing) || string.IsNullOrEmpty(pdfBox)) return Missing<List<Code?>>(need);
        // A file that was named and is not there is a mistake in the setup, and no reason to skip.
        foreach (string jar in new[] { zxing, pdfBox }) if (!File.Exists(jar)) throw new FileNotFoundException($"There is no file {jar}, which {JarVariable} or {IndependentReader.JarVariable} names.");
        return InFolder(folder =>
        {
            var names = new Dictionary<byte[], string>(ReferenceEqualityComparer.Instance);
            var lines = places.Select((place, i) =>
            {
                if (!names.TryGetValue(place.File, out string? name))
                {
                    names[place.File] = name = Path.Combine(folder, $"{names.Count}.{(place.File.AsSpan().StartsWith("%PDF"u8) ? "pdf" : "png")}");
                    File.WriteAllBytes(name, place.File);
                }
                return string.Create(CultureInfo.InvariantCulture, $"{name}\t{place.Page}\t{place.Password}\t{place.Dpi}\t{(place.Smooth ? 1 : 0)}\t{place.X}\t{place.Y}\t{place.Width}\t{place.Height}\t{(pictures is null ? "" : Picture(folder, i))}\t{(place.Gs1 ? 1 : 0)}");
            }).ToList();
            string asked = Path.Combine(folder, "places.txt"), answered = Path.Combine(folder, "codes.txt");
            File.WriteAllLines(asked, lines);
            var (exitCode, printed, errors) = Run(IndependentReader.Java(), ["-Xms16m", "-XX:+UseSerialGC", "-Djava.awt.headless=true", "-cp", pdfBox + Path.PathSeparator + zxing,
                Path.Combine(AppContext.BaseDirectory, "readers", "ReadCodes.java"), asked, answered]);
            if (exitCode != 0 || !File.Exists(answered)) throw new InvalidOperationException($"ReadCodes.java ended with code {exitCode}. It printed: {errors}{printed}");
            var codes = File.ReadAllLines(answered).Select(line => line.Split('\t') is [var format, var identifier, var text, var corrected]
                ? new Code(format, identifier, Encoding.UTF8.GetString(Convert.FromHexString(text)), corrected.Length > 0 ? int.Parse(corrected, CultureInfo.InvariantCulture) : null) : null).ToList();
            Assert.Equal(places.Count, codes.Count);
            pictures?.AddRange(places.Select((_, i) => File.ReadAllBytes(Picture(folder, i))));
            return codes;
        });
    }

    /// <summary>The text ZBar reads from each picture; null where it reads none. Skips the calling test when it is not there, and on systems other than Linux.</summary>
    public static List<string?> ReadWithZBar(IReadOnlyList<byte[]> pictures)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "ZBar is asked on Linux only.");
        try { Run("zbarimg", ["--version"]); }
        catch (System.ComponentModel.Win32Exception) { return Missing<List<string?>>("A second opinion needs ZBar's program zbarimg, which is in the package zbar-tools."); }
        // One start for each picture: for several at once the program does not say which text is from which, but as XML, where it writes
        // every byte beyond ASCII wrong (0.23.93).
        return EachPicture(pictures, picture =>
        {
            // It ends with 4 where the picture has no code that it can read.
            var (exitCode, printed, errors) = Run("zbarimg", ["--quiet", "--raw", picture]);
            if (exitCode is not (0 or 4)) throw new InvalidOperationException($"zbarimg ended with code {exitCode}. It printed: {errors}");
            return exitCode == 0 ? printed[..^1] : null;   // without the line end after it
        });
    }

    /// <summary>
    /// What dmtxread, of dmtx-utils, reads from each picture of a Data Matrix; null where it reads none. Skips the calling test when it is not there, and on systems other than Linux.
    /// </summary>
    /// <remarks>
    /// It gives the bytes of a code, here as the characters of Latin-1 that they are, with U+001D for the mark at the start of a GS1 DataMatrix and for each separator. It does not know the
    /// mark for UTF-8: it gives that as U+001A, and then the bytes one by one, which <see cref="FromDmtx"/> puts together.
    /// </remarks>
    public static List<string?> ReadWithDmtx(IReadOnlyList<byte[]> pictures)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "dmtxread is asked on Linux only.");
        try { Run("dmtxread", ["--version"]); }
        catch (System.ComponentModel.Win32Exception) { return Missing<List<string?>>("A second opinion on a Data Matrix needs the program dmtxread, which is in the package dmtx-utils."); }
        return EachPicture(pictures, picture =>
        {
            // Of small pictures in black and white it misses about one in two hundred. A camera moves: what was not read is looked at once more, from twice as far away.
            foreach (string size in new[] { "--shrink=1", "--shrink=2" })
            {
                // It ends with 1 where the picture has no code that it can read. A search that finds nothing would go on for long in a large picture.
                var (exitCode, printed, errors) = Run("dmtxread", ["--stop-after=1", "--unicode", "--gs1=29", "--milliseconds=20000", size, picture]);
                if (exitCode is not (0 or 1) || errors.Length > 0) throw new InvalidOperationException($"dmtxread ended with code {exitCode}. It printed: {errors}");
                if (exitCode == 0) return printed;
            }
            return null;
        });
    }

    /// <summary>The text of a code that <see cref="ReadWithDmtx"/> read, with its bytes taken as UTF-8 where the code has the mark for it.</summary>
    public static string? FromDmtx(string? read) => read is ['\u001A', ..] ? Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(read[1..])) : read;

    /// <summary>What a program reads from each picture, given to it as a file.</summary>
    private static List<string?> EachPicture(IReadOnlyList<byte[]> pictures, Func<string, string?> work) => InFolder(folder =>
    {
        var read = new string?[pictures.Count];
        Parallel.For(0, pictures.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            File.WriteAllBytes(Picture(folder, i), pictures[i]);
            read[i] = work(Picture(folder, i));
        });
        return read.ToList();
    });

    private static string Picture(string folder, int i) => Path.Combine(folder, $"code{i}.png");

    internal static T Missing<T>(string what)
    {
        if (IndependentReader.IsRequired) Assert.Fail(what + " It is required here, so this is a failure and not a skip.");
        Assert.Skip(what);
        return default!;
    }

    internal static T InFolder<T>(Func<string, T> work)
    {
        string folder = Directory.CreateTempSubdirectory("nuxpdf-codes-").FullName;
        try { return work(folder); }
        finally { try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    internal static (int ExitCode, string Printed, string Errors) Run(string program, IEnumerable<string> arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, UseShellExecute = false, CreateNoWindow = true,
        })!;
        var printed = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(5)))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"{program} did not finish within five minutes.");
        }
        process.WaitForExit();
        return (process.ExitCode, printed.Result, errors.Result);
    }
}
