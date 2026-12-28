using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

/// <summary>
/// Text extraction by a program that shares no code with NuxPdf. A test uses it to check that text NuxPdf wrote
/// is there for someone else's reader, such as a search or a signing service looking for its anchor. It says
/// nothing about screen readers, which go by the document's structure and not by extracted text.
/// </summary>
/// <remarks>
/// <para>CI uses Apache PDFBox, pinned and verified in <c>.github/workflows/ci.yml</c>, which sets
/// <c>NUXPDF_PDFBOX_JAR</c> to the downloaded file. A machine without it uses <c>pdftotext</c> when that is
/// installed: Git for Windows brings Xpdf's, and on Linux it is Poppler's.</para>
/// <para>With neither, a test that asks for text is skipped and says why. On GitHub Actions, and wherever
/// <c>NUXPDF_REQUIRE_INDEPENDENT_READER</c> is 1, that skip is a failure, so the check cannot quietly stop
/// running in CI.</para>
/// <para>A reader that finds no text returns an empty string. A test that checks text is absent should
/// therefore also check text that is present, or an empty read would pass it.</para>
/// </remarks>
internal static partial class IndependentReader
{
    /// <summary>Environment variable holding the path of <c>pdfbox-app-x.y.z.jar</c>.</summary>
    public const string JarVariable = "NUXPDF_PDFBOX_JAR";

    /// <summary>Environment variable that, when it is 1 or true, makes a missing reader a failure instead of a skip.</summary>
    public const string RequiredVariable = "NUXPDF_REQUIRE_INDEPENDENT_READER";

    /// <summary>What PDFBox prints when it gives up on a file. It exits with code 0 all the same.</summary>
    private const string PdfBoxGaveUp = "Error extracting text for document";

    // Java asks the system for a sixty-fourth of the memory at its start, and for more to collect it with several threads. A test's
    // file needs little of that, and where the tests have taken most of the memory, Java would not start. It still grows when it has to.
    private const string SmallStart = "-Xms16m", OneCollector = "-XX:+UseSerialGC";

    public const string PdfBox = "Apache PDFBox";
    public const string PdfToText = "pdftotext";

    private const string HowToGetOne =
        "No independent PDF reader was found. Set " + JarVariable + " to the path of Apache PDFBox's pdfbox-app jar " +
        "(Java is needed to run it), or install pdftotext (it comes with Git for Windows, and with poppler-utils on Linux).";

    private sealed record Tool(string Name, string Program, string? Jar);

    private static readonly Lazy<Tool?> Found = new(Find);

    /// <summary>The reader in use, <see cref="PdfBox"/> or <see cref="PdfToText"/>; null when there is none.</summary>
    public static string? Name => Found.Value?.Name;

    /// <summary>
    /// Whether a missing reader is a failure and not a skip: when <see cref="RequiredVariable"/> is 1 or true, and
    /// always on GitHub Actions, so that removing the variable from the workflow cannot switch the check off.
    /// </summary>
    public static bool IsRequired => IsOn(RequiredVariable) || IsOn("GITHUB_ACTIONS");

    private static bool IsOn(string variable) =>
        Environment.GetEnvironmentVariable(variable)?.Trim() is { } value &&
        (value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The text of a PDF as the independent reader extracts it, with every run of white space made one space,
    /// because readers differ in where they put line ends. Skips the calling test when there is no reader.
    /// </summary>
    /// <param name="password">The password that opens the file, when it has one.</param>
    /// <param name="page">A page number, from 1, to read only that page; all pages when omitted.</param>
    /// <exception cref="IndependentReaderException">The reader could not read the file.</exception>
    public static string TextOf(byte[] pdf, string? password = null, int? page = null) => Read(pdf, password, page).Text;

    /// <summary>The text exactly as the reader wrote it, line ends included.</summary>
    /// <exception cref="IndependentReaderException">The reader could not read the file.</exception>
    public static string RawTextOf(byte[] pdf, string? password = null, int? page = null) => Read(pdf, password, page).RawText;

    /// <summary>What the reader made of a PDF: the text, and anything it printed while reading, such as warnings.</summary>
    /// <param name="Text">The text with every run of white space made one space.</param>
    /// <param name="RawText">The text exactly as the reader wrote it.</param>
    /// <param name="Messages">What the reader printed; empty when it had nothing to say.</param>
    public sealed record Reading(string Text, string RawText, string Messages);

    /// <summary>Reads a PDF and also returns what the reader printed. Skips the calling test when there is no reader.</summary>
    /// <exception cref="IndependentReaderException">The reader could not read the file.</exception>
    public static Reading Read(byte[] pdf, string? password = null, int? page = null)
    {
        var tool = Found.Value;
        if (tool is null)
        {
            if (IsRequired) Assert.Fail(HowToGetOne + " " + RequiredVariable + " is set, so this is a failure and not a skip.");
            Assert.Skip(HowToGetOne);
        }

        string folder = Path.Combine(Path.GetTempPath(), "nuxpdf-reader-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string input = Path.Combine(folder, "in.pdf"), output = Path.Combine(folder, "out.txt");
            File.WriteAllBytes(input, pdf);
            var (exitCode, messages) = Run(Command(tool, input, output, password, page), TimeSpan.FromSeconds(120));
            // PDFBox exits with code 0 even when it fails, and may have started its output file by then. So it has
            // failed when it says so, and any reader has failed when it leaves no output.
            bool gaveUp = tool.Jar is not null && messages.Contains(PdfBoxGaveUp, StringComparison.OrdinalIgnoreCase);
            if (exitCode != 0 || gaveUp || !File.Exists(output)) throw new IndependentReaderException(tool.Name, exitCode, messages.Trim());
            string raw = File.ReadAllText(output, Encoding.UTF8);
            return new Reading(Regex.Replace(raw, @"\s+", " ").Trim(), raw, messages.Trim());
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// Every page as PDFBox paints it on white at 72 dots an inch, a pixel for each point: its width, its height and
    /// three bytes (red, green, blue) for each pixel, the top row first. Skips the calling test when PDFBox is not there.
    /// </summary>
    public static List<(int Width, int Height, byte[] Rgb)> RenderEveryPage(byte[] pdf)
    {
        const string needsPdfBox = "Painting a page needs Apache PDFBox: set " + JarVariable + " to the path of its pdfbox-app jar.";
        if (Found.Value is not { Jar: not null } tool)
        {
            if (IsRequired) Assert.Fail(needsPdfBox + " " + RequiredVariable + " is set, so this is a failure and not a skip.");
            Assert.Skip(needsPdfBox);
            return [];
        }
        string folder = Path.Combine(Path.GetTempPath(), "nuxpdf-reader-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string input = Path.Combine(folder, "in.pdf");
            File.WriteAllBytes(input, pdf);
            var start = new ProcessStartInfo(tool.Program) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            // https://pdfbox.apache.org/3.0/commandline.html, "Render": one file for each page, <prefix>-<page>.bmp.
            foreach (var argument in new[] { SmallStart, OneCollector, "-jar", tool.Jar, "render", "-i=" + input, "-format=bmp", "-dpi=72", "-color=RGB", "-prefix=" + Path.Combine(folder, "page") })
                start.ArgumentList.Add(argument);
            var (exitCode, messages) = Run(start, TimeSpan.FromSeconds(300));
            var pages = new List<(int, int, byte[])>();
            for (int page = 1; File.Exists(Path.Combine(folder, $"page-{page}.bmp")); page++)
            {
                // A BMP file: where the pixels start at byte 10, width and height at 18 and 22, 24 bits a pixel as
                // blue, green, red, the bottom row first, each row filled up to a multiple of four bytes.
                byte[] bmp = File.ReadAllBytes(Path.Combine(folder, $"page-{page}.bmp"));
                int at = BitConverter.ToInt32(bmp, 10), width = BitConverter.ToInt32(bmp, 18), height = BitConverter.ToInt32(bmp, 22), row = (width * 3 + 3) / 4 * 4;
                Assert.True(BitConverter.ToInt16(bmp, 28) == 24 && height > 0, "PDFBox wrote a BMP file of 24 bits a pixel, the bottom row first");
                var rgb = new byte[width * height * 3];
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                        for (int c = 0; c < 3; c++) rgb[(y * width + x) * 3 + c] = bmp[at + (height - 1 - y) * row + x * 3 + 2 - c];
                pages.Add((width, height, rgb));
            }
            if (exitCode != 0 || pages.Count == 0) throw new IndependentReaderException(tool.Name, exitCode, messages.Trim());
            return pages;
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static ProcessStartInfo Command(Tool tool, string input, string output, string? password, int? page)
    {
        var start = new ProcessStartInfo(tool.Program)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        if (tool.Jar is not null)
        {
            // https://pdfbox.apache.org/3.0/commandline.html, "Extract text".
            foreach (var argument in new[] { SmallStart, OneCollector, "-jar", tool.Jar, "export:text", "-i=" + input, "-o=" + output, "-encoding=UTF-8" })
                start.ArgumentList.Add(argument);
            if (password is not null) start.ArgumentList.Add("-password=" + password);
            if (page is int only) { start.ArgumentList.Add("-startPage=" + only); start.ArgumentList.Add("-endPage=" + only); }
        }
        else
        {
            // The same options in Xpdf's and Poppler's pdftotext. -raw keeps the order the text was written in.
            start.ArgumentList.Add("-enc");
            start.ArgumentList.Add("UTF-8");
            start.ArgumentList.Add("-raw");
            // pdftotext asks which password it is; given as both, it opens the file with either.
            if (password is not null)
                foreach (var argument in new[] { "-upw", password, "-opw", password }) start.ArgumentList.Add(argument);
            if (page is int only)
                foreach (var argument in new[] { "-f", only.ToString(), "-l", only.ToString() }) start.ArgumentList.Add(argument);
            start.ArgumentList.Add(input);
            start.ArgumentList.Add(output);
        }
        return start;
    }

    private static (int ExitCode, string Messages) Run(ProcessStartInfo start, TimeSpan limit)
    {
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"{start.FileName} did not start.");
        // Both streams are read while the program runs, so a full pipe cannot stall it.
        var standardOutput = process.StandardOutput.ReadToEndAsync();
        var standardError = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(limit))
        {
            // Wait for it to be gone, so that the files it had open can be deleted. Whatever goes wrong in
            // stopping it, the caller should hear about the timeout.
            try { process.Kill(entireProcessTree: true); process.WaitForExit(TimeSpan.FromSeconds(10)); }
            catch (Exception e) when (e is InvalidOperationException or Win32Exception or AggregateException or NotSupportedException) { }
            // What it printed until then often says what it was busy with.
            string printed = "";
            try
            {
                if (Task.WaitAll(new Task[] { standardOutput, standardError }, TimeSpan.FromSeconds(5)))
                    printed = (standardError.Result + standardOutput.Result).Trim();
            }
            catch (AggregateException) { }
            throw new TimeoutException($"{start.FileName} did not finish within {limit.TotalSeconds:0} seconds." + (printed.Length > 0 ? " It had printed: " + printed : ""));
        }
        process.WaitForExit();
        return (process.ExitCode, standardError.Result + standardOutput.Result);
    }

    private static Tool? Find()
    {
        string? jar = Environment.GetEnvironmentVariable(JarVariable);
        if (!string.IsNullOrEmpty(jar))
        {
            // A jar that was asked for and cannot be used is a mistake in the setup. It is not a reason to fall
            // back to another reader, or to skip.
            if (!File.Exists(jar)) throw new FileNotFoundException($"{JarVariable} names a file that does not exist: {jar}");
            string java = Java();
            if (!Starts(java, "-version")) throw new InvalidOperationException($"{JarVariable} is set, but Java could not be run as '{java}'.");
            var pdfBox = new Tool(PdfBox, java, jar);
            LetPdfBoxFindTheFonts(pdfBox);
            return pdfBox;
        }
        foreach (string candidate in PdfToTextCandidates())
            if (Starts(candidate, "-v")) return new Tool(PdfToText, candidate, null);
        return null;
    }

    /// <summary>A page whose two fonts are not embedded, which is what makes PDFBox look for fonts on the machine.</summary>
    private const string FontsNotEmbedded = "%PDF-1.4\n1 0 obj <</Type /Catalog /Pages 2 0 R>> endobj\n2 0 obj <</Type /Pages /Kids [3 0 R] /Count 1>> endobj\n" +
        "3 0 obj <</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources <</Font <</F1 5 0 R /F2 6 0 R>>>> /Contents 4 0 R>> endobj\n" +
        "4 0 obj <</Length 43>> stream\nBT /F1 12 Tf (one) Tj /F2 12 Tf (two) Tj ET\nendstream endobj\n" +
        "5 0 obj <</Type /Font /Subtype /Type1 /BaseFont /Helvetica>> endobj\n" +
        "6 0 obj <</Type /Font /Subtype /Type1 /BaseFont /Courier>> endobj\ntrailer <</Root 1 0 R>>\n";

    /// <summary>How long PDFBox may take over its first read on a machine. See <see cref="LetPdfBoxFindTheFonts"/>.</summary>
    private static readonly TimeSpan FirstReadLimit = TimeSpan.FromMinutes(15);

    /// <summary>Has PDFBox read one file with fonts that are not embedded, before any test reads one.</summary>
    /// <remarks>
    /// The first time PDFBox meets a font that is not embedded, it reads every font installed on the machine and
    /// writes what it found to a file in the user's folder; later runs read that file. On a GitHub Windows runner,
    /// with 346 font files, that first read took 105 seconds on an idle machine, against 1.3 seconds on the Linux
    /// runner and 1.5 seconds for every later read on Windows (measured on 13 December 2026). Inside a test it ran
    /// up against the 120 seconds a read is given, and failed the build now and then. So it happens here, once for
    /// a test run, with time to spare, and every read that a test asks for is an ordinary one.
    /// </remarks>
    private static void LetPdfBoxFindTheFonts(Tool tool)
    {
        string folder = Path.Combine(Path.GetTempPath(), "nuxpdf-reader-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string input = Path.Combine(folder, "in.pdf"), output = Path.Combine(folder, "out.txt");
            File.WriteAllBytes(input, Encoding.Latin1.GetBytes(FontsNotEmbedded));
            var (exitCode, messages) = Run(Command(tool, input, output, null, null), FirstReadLimit);
            if (exitCode != 0 || !File.Exists(output) || !File.ReadAllText(output, Encoding.UTF8).Contains("one"))
                throw new InvalidOperationException(
                    $"{tool.Name} could not read a one-page file with two standard fonts, so it cannot be the independent reader. " +
                    $"Exit code {exitCode}. It printed: {messages.Trim()}");
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    internal static string Java()
    {
        string? home = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrEmpty(home))
        {
            string inHome = Path.Combine(home, "bin", OperatingSystem.IsWindows() ? "java.exe" : "java");
            if (File.Exists(inHome)) return inHome;
        }
        return "java";
    }

    private static IEnumerable<string> PdfToTextCandidates()
    {
        yield return "pdftotext";
        if (!OperatingSystem.IsWindows()) yield break;
        // Git for Windows has it, but puts only its "cmd" folder on the PATH.
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
            if (!string.IsNullOrEmpty(root)) yield return Path.Combine(root, "Git", "mingw64", "bin", "pdftotext.exe");
    }

    /// <summary>
    /// Whether a program can be started at all. Its exit code is not looked at: pdftotext -v exits with 99. A
    /// program that starts and is broken is found out by the first read, which reports what it printed.
    /// </summary>
    private static bool Starts(string program, string argument)
    {
        try
        {
            var start = new ProcessStartInfo(program, argument)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            Run(start, TimeSpan.FromSeconds(20));
            return true;
        }
        catch (Win32Exception) { return false; }       // not installed, or not on the PATH
        catch (InvalidOperationException) { return false; }
        catch (TimeoutException) { return false; }
    }
}

/// <summary>The independent reader ran and could not read the file, for example because it needs a password.</summary>
internal sealed class IndependentReaderException(string reader, int exitCode, string messages)
    : Exception($"{reader} could not read the PDF (exit code {exitCode}): {messages}")
{
    /// <summary>What the reader printed.</summary>
    public string Messages { get; } = messages;
}
