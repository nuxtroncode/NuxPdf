using System.Text;
using Xunit;

/// <summary>
/// Keeps the PDFs the tests save, so that a tool outside the tests can check them. When the environment
/// variable <c>NUXPDF_TEST_OUTPUT</c> names a folder, the helpers that save a sound document for a test
/// (<see cref="TestSupport.RoundTrip"/>, <c>ReferenceDocuments.Save</c> and the <c>Saved</c> helpers of the
/// test classes) also write the bytes there, named after the test class and method and a counter. CI sets
/// the variable on Linux and runs <c>qpdf --check</c> on every file; docs/working-agreement.md, "CI", says why.
/// With the variable unset nothing is written and nothing is copied.
/// <para>
/// Helpers for a file that is damaged or hostile on purpose, or that is not meant to be a sound PDF
/// (<c>RawPdf</c>, <c>DamagedPdfs</c>, <c>HostileFiles</c>, the builders in <c>CryptFilterTests</c>), never
/// write here, and neither does <c>ImportTests.OfAFaultySource</c>, for pages copied from a source whose form is
/// faulty on purpose. CI fails on any warning of the checker, so a file that is faulty on purpose stays out. A protected file is written with the password the test used, in <c>&lt;name&gt;.pdf.password</c>.
/// </para>
/// </summary>
internal static class TestOutput
{
    public const string Variable = "NUXPDF_TEST_OUTPUT";

    /// <summary>The longest file name, in characters. The sidecar's <c>.password</c> comes on top of the PDF's name.</summary>
    internal const int MaxNameLength = 150;
    private const string Extension = ".pdf", SidecarExtension = ".password";

    private static readonly string? Folder = string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)) ? null : Environment.GetEnvironmentVariable(Variable)!.Trim();
    private static int counter;

    /// <summary>A full run lays out eight times the random documents of a quick one. What is kept stays small: no file over 8 MB, and no more than 600 MB in all.</summary>
    internal const long MaxFileBytes = 8L << 20, MaxTotalBytes = 600L << 20;
    private static long total;

    /// <summary>Writes a PDF a test saved to the folder in <c>NUXPDF_TEST_OUTPUT</c>, if there is one. Returns the bytes.</summary>
    public static byte[] Record(byte[] pdf, string? password = null) =>
        Folder is null || pdf.Length > MaxFileBytes || Interlocked.Add(ref total, pdf.Length) > MaxTotalBytes ? pdf : Record(Folder, pdf, password);

    /// <summary>The same for a given folder, whatever was kept before. Without one nothing is written and the bytes come back as they are.</summary>
    internal static byte[] Record(string? folder, byte[] pdf, string? password)
    {
        if (folder is null) return pdf;
        var test = TestContext.Current;
        string name = (test.TestClass?.TestClassName ?? "NoClass") + "." + (test.TestMethod?.MethodName ?? "NoTest");
        Write(folder, pdf, password, name);
        return pdf;
    }

    /// <summary>
    /// Writes the PDF to a new file in <paramref name="folder"/>, which is made if it is missing, and returns its path.
    /// A file that exists is never replaced: the counter moves on. A password goes to <c>&lt;file&gt;.password</c>, as one line.
    /// </summary>
    internal static string Write(string folder, byte[] pdf, string? password, string testName)
    {
        Directory.CreateDirectory(folder);
        string stem = Safe(testName);
        int room = MaxNameLength - Extension.Length - SidecarExtension.Length - 1 - 6;   // a sidecar stays inside the limit too; "-" and up to six digits of counter
        if (stem.Length > room) stem = stem[..room];
        while (true)
        {
            string path = Path.Combine(folder, $"{stem}-{Interlocked.Increment(ref counter)}{Extension}");
            try
            {
                using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) file.Write(pdf);
            }
            catch (IOException) when (File.Exists(path)) { continue; }   // from an earlier run: take the next number
            if (!string.IsNullOrEmpty(password) && password.IndexOfAny(['\r', '\n']) < 0)
                File.WriteAllText(path + SidecarExtension, password + "\n", new UTF8Encoding(false));
            return path;
        }
    }

    /// <summary>The name with every character but a letter, digit, <c>-</c>, <c>_</c> and <c>.</c> made an underscore.</summary>
    internal static string Safe(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (char c in name) sb.Append(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_' or '.' ? c : '_');
        return sb.ToString();
    }
}

public static class TestOutputTests
{
    private static string NewFolder() => Path.Combine(Path.GetTempPath(), "nuxpdf-test-output-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public static void AFolderGetsTheFileNamedAfterTheTest()
    {
        string folder = NewFolder();
        try
        {
            byte[] pdf = "%PDF-1.7 one"u8.ToArray();
            string path = TestOutput.Write(folder, pdf, null, "My.Class.Method");
            Assert.Equal(pdf, File.ReadAllBytes(path));
            Assert.StartsWith("My.Class.Method-", Path.GetFileName(path));
            Assert.EndsWith(".pdf", path);
            Assert.False(File.Exists(path + ".password"));
            Assert.Single(Directory.GetFiles(folder));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public static void AProtectedFileGetsItsPasswordInASidecar()
    {
        string folder = NewFolder();
        try
        {
            string path = TestOutput.Write(folder, "x"u8.ToArray(), "open-me", "A.B");
            Assert.Equal("open-me\n", File.ReadAllText(path + ".password"));
            Assert.Equal(2, Directory.GetFiles(folder).Length);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public static void NamesAreSafeShortAndNeverTaken()
    {
        string folder = NewFolder();
        try
        {
            string a = TestOutput.Write(folder, [1], "pw", "Class<T>.Method(a b/c\\d:e)" + new string('x', 400));
            string b = TestOutput.Write(folder, [2], null, "Class<T>.Method(a b/c\\d:e)" + new string('x', 400));
            Assert.NotEqual(a, b);
            foreach (string path in Directory.GetFiles(folder))
            {
                string name = Path.GetFileName(path);
                Assert.True(name.Length <= TestOutput.MaxNameLength, name);
                Assert.Matches("^[A-Za-z0-9_.-]+$", name);
            }
            Assert.Equal([1], File.ReadAllBytes(a));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public static void FilesWrittenAtTheSameTimeDoNotCollide()
    {
        string folder = NewFolder();
        try
        {
            Parallel.For(0, 200, i => TestOutput.Write(folder, [(byte)i], null, "Same.Name"));
            Assert.Equal(200, Directory.GetFiles(folder).Length);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public static void AnEarlierRunsFileIsKept()
    {
        string folder = NewFolder();
        try
        {
            string first = TestOutput.Write(folder, [1], null, "Again");
            // Whatever number comes next is taken already, as it is when a folder is used twice.
            string next = Path.Combine(folder, "Again-" + (int.Parse(Path.GetFileNameWithoutExtension(first).Split('-')[^1]) + 1) + ".pdf");
            File.WriteAllBytes(next, [9]);
            string second = TestOutput.Write(folder, [2], null, "Again");
            Assert.NotEqual(next, second);
            Assert.Equal([9], File.ReadAllBytes(next));
            Assert.Equal([2], File.ReadAllBytes(second));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public static void WithoutAFolderNothingIsWrittenAndTheBytesAreTheSame()
    {
        // What Record(pdf) does with the variable unset: it is given no folder.
        byte[] pdf = [1, 2, 3];
        Assert.Same(pdf, TestOutput.Record(null, pdf, null));
        Assert.Same(pdf, TestOutput.Record(null, pdf, "pw"));
    }

    [Fact]
    public static void AFolderGetsTheFileOfTheRunningTest()
    {
        string folder = NewFolder();
        try
        {
            byte[] pdf = [7, 8];
            Assert.Same(pdf, TestOutput.Record(folder, pdf, "pw"));
            string file = Assert.Single(Directory.GetFiles(folder, "*.pdf"));
            Assert.StartsWith("TestOutputTests.AFolderGetsTheFileOfTheRunningTest-", Path.GetFileName(file));
            Assert.Equal(pdf, File.ReadAllBytes(file));
            Assert.Equal("pw\n", File.ReadAllText(file + ".password"));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}
