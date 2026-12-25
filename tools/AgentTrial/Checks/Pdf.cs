using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

/// <summary>A tool is missing or did something unexpected, so the PDF was not judged at all.</summary>
sealed class CannotCheck(string message) : Exception(message);

/// <summary>One word of a page and its box, in points from the top left corner of the page as it is shown.</summary>
sealed record Word(string Text, double Left, double Top, double Right, double Bottom);

/// <summary>A page as it is shown: turned, where the file says so.</summary>
sealed record Page(double Width, double Height, IReadOnlyList<Word> Words, JsonElement Dictionary)
{
    /// <summary>Every place where these words follow each other, as one box around them.</summary>
    public List<Word> Find(string phrase)
    {
        string[] wanted = phrase.Split(' ');
        var found = new List<Word>();
        for (int at = 0; at + wanted.Length <= Words.Count; at++)
        {
            var these = Words.Skip(at).Take(wanted.Length).ToList();
            if (these.Select(word => word.Text).SequenceEqual(wanted))
                found.Add(new Word(phrase, these.Min(w => w.Left), these.Min(w => w.Top), these.Max(w => w.Right), these.Max(w => w.Bottom)));
        }
        return found;
    }

    /// <summary>The words that stand on one line with this one, from left to right.</summary>
    public string LineOf(Word word) =>
        string.Join(' ', Words.Where(w => Math.Abs(w.Bottom - word.Bottom) < 3).OrderBy(w => w.Left).Select(w => w.Text));
}

/// <summary>A PDF as qpdf, Poppler's pdftotext, Apache PDFBox and veraPDF read it.</summary>
sealed class Pdf
{
    readonly string _path;
    readonly string _password;
    readonly Dictionary<string, JsonElement> _objects = [];

    public JsonElement Json { get; }
    public List<Page> Pages { get; } = [];

    /// <exception cref="InvalidDataException">qpdf finds a fault in the file; the message is what it says.</exception>
    public Pdf(string path, string password = "")
    {
        (_path, _password) = (path, password);
        // Exit code 3 is a warning, which counts as a fault here as it does in CI.
        var check = Tool.Run("qpdf", $"--password={password}", "--check", path);
        if (check.Code != 0) throw new InvalidDataException("qpdf --check: " + string.Join(" / ", check.All.Split('\n').Where(line => Regex.IsMatch(line, "ERROR|WARNING|qpdf:")).Take(3)));

        Json = JsonDocument.Parse(Tool.Run("qpdf", $"--password={password}", "--json", path).Out).RootElement;
        foreach (var one in Json.GetProperty("qpdf")[1].EnumerateObject())
            _objects[one.Name] = one.Value.TryGetProperty("value", out var value) ? value : one.Value.GetProperty("stream").GetProperty("dict");

        // pdftotext puts characters into its page titles that XML does not allow; only the words are read.
        string boxes = Tool.Run("pdftotext", "-bbox", "-upw", password, "-opw", password, path, "-").Out;
        var words = Regex.Matches(boxes, "<page .*?</page>", RegexOptions.Singleline).Select(match => XElement.Parse(match.Value)).ToList();
        var pages = Json.GetProperty("pages").EnumerateArray().Select(page => _objects["obj:" + page.GetProperty("object").GetString()]).ToList();
        if (words.Count != pages.Count) throw new CannotCheck($"qpdf counts {pages.Count} pages and pdftotext {words.Count}");
        foreach (var (page, dictionary) in words.Zip(pages))
        {
            double width = Number(page, "width"), height = Number(page, "height");
            // The words are where the reader sees them, but width and height are those of the page before it is turned.
            if (Inherited(dictionary, "/Rotate") is { ValueKind: JsonValueKind.Number } turn && turn.GetInt32() % 180 != 0) (width, height) = (height, width);
            Pages.Add(new Page(width, height, [.. page.Elements("word").Select(w =>
                new Word(w.Value, Number(w, "xMin"), Number(w, "yMin"), Number(w, "xMax"), Number(w, "yMax")))], dictionary));
        }

        static double Number(XElement element, string name) => double.Parse(element.Attribute(name)!.Value, CultureInfo.InvariantCulture);
    }

    public JsonElement Trailer => _objects["trailer"];

    public JsonElement Catalog => Get(Trailer, "/Root");

    /// <summary>What a dictionary holds under a name, following a reference; undefined when it holds nothing.</summary>
    public JsonElement Get(JsonElement dictionary, string name)
    {
        if (dictionary.ValueKind != JsonValueKind.Object || !dictionary.TryGetProperty(name, out var value)) return default;
        return value.ValueKind == JsonValueKind.String && _objects.TryGetValue("obj:" + value.GetString(), out var target) ? target : value;
    }

    /// <summary>A text or a name as it is meant, without the mark qpdf puts before a text; empty when there is none.</summary>
    public string TextIn(JsonElement dictionary, string name) =>
        Get(dictionary, name) is { ValueKind: JsonValueKind.String } value ? Regex.Replace(value.GetString()!, "^u:", "") : "";

    JsonElement Inherited(JsonElement page, string name)
    {
        for (int depth = 0; depth < 50 && page.ValueKind == JsonValueKind.Object; depth++, page = Get(page, "/Parent"))
            if (Get(page, name) is { ValueKind: not JsonValueKind.Undefined } value) return value;
        return default;
    }

    /// <summary>Every dictionary of the file, also those inside others.</summary>
    public IEnumerable<JsonElement> Dictionaries()
    {
        var left = new Stack<JsonElement>(_objects.Values);
        while (left.TryPop(out var one))
        {
            if (one.ValueKind == JsonValueKind.Array) foreach (var item in one.EnumerateArray()) left.Push(item);
            if (one.ValueKind != JsonValueKind.Object) continue;
            yield return one;
            foreach (var entry in one.EnumerateObject()) left.Push(entry.Value);
        }
    }

    /// <summary>The fonts of the file without the tag of a subset, and whether each is embedded.</summary>
    public List<(string Name, bool Embedded)> Fonts() =>
        [.. Dictionaries().Where(one => TextIn(one, "/Type") == "/Font" && TextIn(one, "/Subtype") != "/Type0").Select(font =>
        {
            var descriptor = Get(font, "/FontDescriptor");
            bool embedded = new[] { "/FontFile", "/FontFile2", "/FontFile3" }.Any(file => Get(descriptor, file).ValueKind == JsonValueKind.Object);
            return (Regex.Replace(TextIn(font, "/BaseFont"), "^/([A-Z]{6}\\+)?", ""), embedded || TextIn(font, "/Subtype") == "/Type3");
        }).Distinct()];

    /// <summary>The text of the whole file as PDFBox reads it, with every run of white space made one space.</summary>
    public string PdfBoxText()
    {
        string folder = Directory.CreateTempSubdirectory("agent-trial-").FullName;
        try
        {
            string output = Path.Combine(folder, "text");
            var run = PdfBox("export:text", "-encoding=UTF-8", "-i=" + _path, "-o=" + output);
            // PDFBox exits with code 0 even when it fails.
            if (!File.Exists(output) || run.All.Contains("Error extracting text")) throw new InvalidDataException("PDFBox cannot read the text: " + run.All.Trim());
            return Regex.Replace(File.ReadAllText(output, Encoding.UTF8), @"\s+", " ");
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    /// <summary>Every page as PDFBox paints it: a function that gives the brightness (0 to 765) of the point x, y from the top left.</summary>
    public List<Func<int, int, int>> Paint()
    {
        string folder = Directory.CreateTempSubdirectory("agent-trial-").FullName;
        try
        {
            var run = PdfBox("render", "-format=bmp", "-dpi=72", "-color=RGB", "-i=" + _path, "-prefix=" + Path.Combine(folder, "page"));
            var pages = new List<Func<int, int, int>>();
            for (int n = 1; File.Exists(Path.Combine(folder, $"page-{n}.bmp")); n++)
            {
                // Where the pixels start is at byte 10, width and height at 18 and 22; three bytes a pixel, the
                // bottom row first, each row filled up to a multiple of four bytes.
                byte[] bmp = File.ReadAllBytes(Path.Combine(folder, $"page-{n}.bmp"));
                int start = BitConverter.ToInt32(bmp, 10), width = BitConverter.ToInt32(bmp, 18), height = BitConverter.ToInt32(bmp, 22), row = (width * 3 + 3) / 4 * 4;
                pages.Add((x, y) => x < 0 || y < 0 || x >= width || y >= height ? 765 : bmp.AsSpan(start + (height - 1 - y) * row + x * 3, 3) is var p ? p[0] + p[1] + p[2] : 0);
            }
            return pages.Count == Pages.Count ? pages : throw new InvalidDataException($"PDFBox paints {pages.Count} of {Pages.Count} pages: {run.All.Trim()}");
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    /// <summary>The rules of PDF/UA-1 that veraPDF finds broken, as clause and test number.</summary>
    public List<string> BrokenAccessibilityRules()
    {
        // The exit code says only that the file is not compliant; the report says why.
        var run = Tool.Run("verapdf", "--flavour", "ua1", "--format", "mrr", _path);
        var report = XDocument.Parse(run.Out).Descendants("validationReport").SingleOrDefault()
            ?? throw new CannotCheck("veraPDF made no report: " + run.All);
        return [.. report.Descendants("rule").Where(rule => rule.Attribute("status")?.Value == "failed")
            .Select(rule => $"{rule.Attribute("clause")?.Value}-{rule.Attribute("testNumber")?.Value}").Distinct()];
    }

    (int Code, string Out, string All) PdfBox(string command, params string[] arguments)
    {
        string jar = Environment.GetEnvironmentVariable("NUXPDF_PDFBOX_JAR") is { Length: > 0 } set && File.Exists(set) ? set
            : throw new CannotCheck("NUXPDF_PDFBOX_JAR does not name PDFBox's pdfbox-app jar");
        return Tool.Run("java", ["-jar", jar, command, .. _password == "" ? Array.Empty<string>() : ["-password=" + _password], .. arguments]);
    }
}

static class Tool
{
    public static (int Code, string Out, string All) Run(string program, params string[] arguments)
    {
        var start = new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 };
        try
        {
            using var process = Process.Start(start)!;
            var errors = process.StandardError.ReadToEndAsync();
            var output = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(TimeSpan.FromMinutes(3)))
            {
                process.Kill(entireProcessTree: true);
                throw new CannotCheck($"{program} did not finish within 3 minutes");
            }
            return (process.ExitCode, output.Result, output.Result + errors.Result);
        }
        catch (Win32Exception)
        {
            throw new CannotCheck($"{program} is not installed, or not on the PATH");
        }
    }
}
