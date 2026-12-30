using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// NuxPdf's own exceptions have one base, <see cref="PdfException"/>, so that one catch covers every file, font or
/// image that cannot be used. What is wrong with a call keeps the types .NET has for it.
/// </summary>
public static partial class PdfExceptionTests
{
    private static byte[] Encrypted()
    {
        var pdf = new PdfDocument { CompressObjects = false };
        pdf.AddPage();
        pdf.Security.Encrypt("user", "owner");
        return pdf.ToArray();
    }

    [Fact]
    public static void EveryExceptionOfNuxPdfHasTheOneBase()
    {
        var own = typeof(PdfDocument).Assembly.GetExportedTypes().Where(typeof(Exception).IsAssignableFrom).ToList();
        string Names(IEnumerable<Type> types) => string.Join(", ", types.Select(type => type.Name).Order(StringComparer.Ordinal));
        Equal(Names([typeof(PdfException), typeof(PdfFormatException), typeof(PdfPasswordException), typeof(PdfNotSupportedException), typeof(PdfFontNotFoundException)]),
            Names(own), "the exceptions of NuxPdf;");
        foreach (var type in own.Where(type => type != typeof(PdfException)))
            True(type.BaseType == typeof(PdfException) && type.IsSealed, type.Name + " derives from PdfException, and nothing derives from it");
        // A class of a program that derived from it would be caught as if NuxPdf had refused a file.
        True(typeof(PdfException).IsAbstract && typeof(PdfException).GetConstructors(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .All(made => made.IsAssembly || made.IsFamilyAndAssembly), "only NuxPdf has kinds of PdfException");
    }

    public static TheoryData<string, Type> WhatCannotBeUsed() => new()
    {
        { "a file that is no PDF", typeof(PdfFormatException) },
        { "a missing password", typeof(PdfPasswordException) },
        { "protection of another kind", typeof(PdfNotSupportedException) },
        { "a file that is no font", typeof(PdfNotSupportedException) },
        { "a font registered from bytes that are none", typeof(PdfNotSupportedException) },
        { "a font that is not registered", typeof(PdfFontNotFoundException) },
        { "a file that is no image", typeof(PdfNotSupportedException) },
        { "an image beyond a limit", typeof(PdfNotSupportedException) },
    };

    [Theory]
    [MemberData(nameof(WhatCannotBeUsed))]
    public static void OneCatchCoversWhateverCannotBeUsed(string what, Type kind)
    {
        Action use = what switch
        {
            "a file that is no PDF" => () => PdfDocument.Open("This is no PDF."u8.ToArray()),
            "a missing password" => () => PdfDocument.Open(Encrypted()),
            "protection of another kind" => () => PdfDocument.Open(Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(Encrypted()).Replace("/Filter /Standard", "/Filter /Standarx"))),
            "a file that is no font" => () => PdfFontFace.FromBytes(new byte[64]),
            "a font registered from bytes that are none" => () => new PdfFontCollection().AddBytes(new byte[64]),
            "a font that is not registered" => () => new PdfFontCollection().GetFamily("Nowhere"),
            "a file that is no image" => () => PdfImage.FromBytes(new byte[64]),
            "an image beyond a limit" => () => PdfImage.FromFile(Asset("logo.png"), new PdfImageOptions { MaxPixels = 1 }),
            _ => throw new ArgumentException(what),
        };
        PdfException? caught = null;
        try { use(); }
        catch (PdfException e) { caught = e; }
        Equal(kind, caught?.GetType(), what + ";");
        True(caught!.Message.Length > 10, "the message says what was found: " + caught.Message);
    }

    /// <summary>
    /// A file opened without its owner password is refused by whatever saves it or copies its pages, with the exception
    /// that a missing password has when a file is opened. HasOwnerAccess tells the two apart.
    /// </summary>
    [Theory]
    [InlineData("user", "user")]
    [InlineData("", "")]
    public static async Task EveryWayToSaveOrCopyAFileWithoutItsOwnerPasswordIsAPdfPasswordException(string userPassword, string password)
    {
        var made = new PdfDocument();
        made.AddPage();
        // A file that permits filling in its form is saved with nothing but that done: see FilledLockedFormTests.
        made.Security.Encrypt(userPassword, "owner", PdfPermissions.None);
        byte[] file = made.ToArray();
        string folder = Directory.CreateTempSubdirectory("nuxpdf-").FullName;
        try
        {
            string path = Path.Combine(folder, "copy.pdf");
            var stream = new MemoryStream();
            var token = TestContext.Current.CancellationToken;
            var ways = new (string What, string Action, Func<PdfDocument, Task> Call)[]
            {
                ("Save(path)", "save a copy", doc => { doc.Save(path); return Task.CompletedTask; }),
                ("Save(stream)", "save a copy", doc => { doc.Save(stream); return Task.CompletedTask; }),
                ("SaveAsync(path)", "save a copy", doc => doc.SaveAsync(path, token)),
                ("SaveAsync(stream)", "save a copy", doc => doc.SaveAsync(stream, token)),
                ("ToArray", "save a copy", doc => { doc.ToArray(); return Task.CompletedTask; }),
                ("Encrypt, then ToArray", "save a copy", doc => { doc.Security.Encrypt("a", "b"); doc.ToArray(); return Task.CompletedTask; }),
                ("RemoveEncryption, then ToArray", "save a copy", doc => { doc.Security.RemoveEncryption(); doc.ToArray(); return Task.CompletedTask; }),
                ("ImportPages", "copy its pages", doc => { new PdfDocument().ImportPages(doc); return Task.CompletedTask; }),
                ("Merge", "copy its pages", doc => { PdfDocument.Merge(new PdfDocument(), doc); return Task.CompletedTask; }),
            };
            foreach (var (what, action, call) in ways)
            {
                var doc = PdfDocument.Open(file, password);
                True(!doc.Security.HasOwnerAccess, what + ": opened without the owner's rights");
                PdfException? refused = null;
                try { await call(doc); }
                catch (PdfException e) { refused = e; }
                Equal(typeof(PdfPasswordException), refused?.GetType(), what + ";");
                Assert.StartsWith($"This document is protected and was opened without its owner password. Open it with the owner password to {action}.", refused!.Message);
                True(stream.Length == 0 && Directory.GetFiles(folder).Length == 0, what + ": nothing is written");
            }
        }
        finally { Directory.Delete(folder, recursive: true); }
        // With the owner password none of this is refused.
        True(PdfDocument.Open(PdfDocument.Open(file, "owner").ToArray(), "owner").Security.HasOwnerAccess, "opened with the owner password it is saved");
    }

    [Fact]
    public static void AMistakeInTheCallKeepsTheTypeDotNetHasForIt()
    {
        Assert.Throws<ArgumentNullException>(() => PdfDocument.Open((byte[])null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfColor(31, 58, 95));
        Assert.Throws<ArgumentException>(() => new PdfDocument().Security.Encrypt("user", ""));
        // Pages of a protected file came, and the program has not said how to protect the result.
        Assert.Throws<InvalidOperationException>(() => PdfDocument.Merge(PdfDocument.Open(Encrypted(), "owner")).ToArray());
        Assert.Throws<KeyNotFoundException>(() => PdfDocument.Open(File.ReadAllBytes(Asset("form.pdf"))).Form["nmae"]);
        Assert.Throws<FileNotFoundException>(() => PdfDocument.Open(Path.Combine(AppContext.BaseDirectory, "no such file.pdf")));
        // The list of pages answers as a list of .NET that cannot be changed does.
        Assert.Throws<NotSupportedException>(() => ((ICollection<PdfPage>)new PdfDocument().Pages).Clear());
    }

    [Fact]
    public static void AnExceptionThatAProgramMakesForATestKeepsItsCause()
    {
        var cause = new IOException("cause");
        var made = new PdfNotSupportedException("refused", cause);
        True(made.Message == "refused" && made.InnerException == cause && new PdfNotSupportedException("refused").InnerException is null, "the message and the cause are kept");
    }

    /// <summary>
    /// The first look at a font reads 32 of its character maps at most. In a font that lists more, the full check of the
    /// table finds that none of them is for Unicode text, when the font is loaded and when it is registered.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(32)]
    [InlineData(33)]
    public static void AFontWithoutAMapForUnicodeIsRefusedHoweverManyMapsItLists(int maps)
    {
        var table = new byte[4 + 8 * maps + 2];
        table[3] = (byte)maps;
        for (int i = 0; i < maps; i++)
        {
            table[4 + 8 * i + 1] = 1;                                  // platform 1, encoding 0: not Unicode
            table[4 + 8 * i + 6] = (byte)((table.Length - 2) >> 8);    // where the map is
            table[4 + 8 * i + 7] = (byte)(table.Length - 2);
        }
        byte[] font = HostileFiles.WithTable(File.ReadAllBytes(Asset("DejaVuSans.ttf")), "cmap", table);
        Equal("Font has no Unicode character map.", Assert.Throws<PdfNotSupportedException>(() => PdfFontFace.FromBytes(font)).Message, "loaded;");
        True(Assert.Throws<PdfNotSupportedException>(() => new PdfFontCollection().AddBytes(font)).Message.Contains("Font has no Unicode character map."), "and registered");
    }

    /// <summary>
    /// Where the source may name the NotSupportedException of .NET: what each such line says, and in which file. Every
    /// other place says that NuxPdf cannot use a file, and that is a <see cref="PdfNotSupportedException"/>. A line is
    /// known by its text and not by its number, so that code that moves does not fail here.
    /// </summary>
    private static readonly (string File, Regex Line)[] OfDotNet =
    [
        ("*", new(@"^\s*public override (long|int|void) (Length|Position|Read|Seek|SetLength|Write)\b.*throw new NotSupportedException\(\);")),   // a stream that is only read or only written
        ("PdfDocument.cs", new("private static NotSupportedException ReadOnly\\(\\) => new\\(\\$\"The pages of a document are changed through the document")),
        ("PdfFont.cs", new(@"public virtual void Encode\(Fonts\.LetterWithMarks\.Glyph glyph, StringBuilder sb\) => throw new NotSupportedException\(\);")),   // a font that has no such letters is never asked
        ("LayoutEngine.cs", new("default: throw new NotSupportedException\\(\\$\"Unknown block type ")),
        ("PdfForm.cs", new(@"internal override FontBinding Bind\(PdfDocument doc\) => throw new NotSupportedException\(\);")),
        ("FontsOfTheProgram.cs", new(@"internal override FontBinding Bind\(PdfDocument doc\) => throw new NotSupportedException\(\);")),
        ("PdfFontCollection.cs", new(@"catch \(Exception e\) when \(e is PdfNotSupportedException or NotSupportedException or IOException or UnauthorizedAccessException\)")),   // from the stream of a program
        ("PdfDocument.Async.cs", new(@"catch \(Exception e\) when \(.*\bUnauthorizedAccessException\b.*\bor NotSupportedException\b")),   // from the file system
        ("Model.cs", new("(<exception cref=\"NotSupportedException\">It is called by a class of a program that derives|throw new NotSupportedException\\(\\$\"The class .* derives from Table,)")),   // about a class, not a file
    ];

    [GeneratedRegex(@"(?<![A-Za-z])NotSupportedException\b")]
    private static partial Regex WithoutPdf();

    [Fact]
    public static void TheSourceNamesTheNotSupportedExceptionOfDotNetOnlyWhereItIsMeant()
    {
        string source = Path.Combine(GuideSamples.RepositoryRoot, "src");
        var used = new int[OfDotNet.Length];
        var wrong = new List<string>();
        foreach (string file in Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories))
        {
            string path = Path.GetRelativePath(source, file).Replace('\\', '/');
            if (path.Contains("/obj/") || path.Contains("/bin/")) continue;
            foreach (string line in File.ReadLines(file).Where(line => WithoutPdf().IsMatch(line)))
            {
                int known = Array.FindIndex(OfDotNet, one => (one.File == "*" || one.File == Path.GetFileName(file)) && one.Line.IsMatch(line));
                if (known < 0) wrong.Add($"{path}: {line.Trim()}");
                else used[known]++;
            }
        }
        True(wrong.Count == 0, "NotSupportedException without Pdf, where PdfNotSupportedException is probably meant: " + string.Join(" | ", wrong));
        for (int i = 0; i < used.Length; i++) True(used[i] > 0, $"a line of {OfDotNet[i].File} is still like {OfDotNet[i].Line}");
        Equal("1 1 1 1 1 1 4 2", string.Join(' ', used[1..]), "how many lines of each kind there are, streams apart;");
    }

    [Fact]
    public static void TheGuideAndTheReadmeNameTheExceptionOfNuxPdf()
    {
        string root = GuideSamples.RepositoryRoot;
        var named = Directory.EnumerateFiles(Path.Combine(root, "docs", "guide"), "*.md").Append(Path.Combine(root, "README.md"))
            .SelectMany(file => File.ReadLines(file).Where(line => WithoutPdf().IsMatch(line)).Select(line => $"{Path.GetFileName(file)}: {line}")).ToList();
        // The row that says that it is not thrown.
        True(named.Count == 1 && named[0].StartsWith("ai-assistants.md: | That a file NuxPdf cannot open gives `null` or a `NotSupportedException`", StringComparison.Ordinal)
            && WithoutPdf().Count(named[0]) == 1, "pages that name NotSupportedException without Pdf: " + string.Join(" | ", named));
    }

    /// <summary>A description that still named NotSupportedException would have a program catch what is not thrown.</summary>
    [Fact]
    public static void NoDescriptionPromisesANotSupportedExceptionOfDotNet()
    {
        var described = XDocument.Load(Path.ChangeExtension(typeof(PdfDocument).Assembly.Location, ".xml"));
        var wrong = described.Descendants("member").Where(member => member.Descendants("exception").Any(one => (string?)one.Attribute("cref") == "T:System.NotSupportedException"))
            .Select(member => (string)member.Attribute("name")!).ToList();
        // A class derived from Table is no matter of a file.
        Equal("M:NuxPdf.Layout.Table.#ctor", string.Join(", ", wrong), "described as throwing NotSupportedException:");
    }
}
