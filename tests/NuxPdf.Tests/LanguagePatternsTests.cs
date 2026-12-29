using System.IO.Compression;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>The hyphenation patterns in the package NuxPdf.Hyphenation, and their notices (NUXPDF-244).</summary>
public static class LanguagePatternsTests
{
    private static readonly Assembly Package = typeof(LanguagePatterns).Assembly;
    private static readonly string Folder = Path.Combine(GuideSamples.RepositoryRoot, "src", "NuxPdf.Hyphenation");
    private static string Text(params string[] path) => File.ReadAllText(Path.Combine([Folder, .. path])).ReplaceLineEndings("\n");

    // Size and SHA-256 of each file as it was published, recorded when it was copied (the commit is in src/NuxPdf.Hyphenation/README.md).
    // A mismatch means a file was changed, damaged or replaced since.
    public static TheoryData<string, int, string> PinnedFiles => new()
    {
        { "hyph-da", 8454, "23e0a50f0c20d632be06f973e700323463961eac737bb14f6c3787675a4f5575" },
        { "hyph-de-1996", 274609, "374ad1ce3263f8a2791ec070ef9b516c532dae64456f3fb656e617e8ae53a9d3" },
        { "hyph-en-gb", 58474, "e95bb4ab350f620c41c231c4785d7bdb4f91949d3e631b30e08b3ead3c340a52" },
        { "hyph-en-us", 34128, "f4ffcd96c5cbc886bdad23f95dcae8edc3cd3620eae62f7946eceda97c4e68f8" },
        { "hyph-es", 42602, "6a2e5f39a991a23d1cd8a23dbd0f6fe96a9f07561a6695f4f3320f47030e236c" },
        { "hyph-fr", 30353, "526cad6fe8f52fcd3caa3fcaf667cb1740cfc14bca198680e00dc343a84594de" },
        { "hyph-it", 5011, "6ce56ed6ed2ca7c0688838e366e6595e0429f984f4fc6e96ec045cebb1e76a47" },
        { "hyph-nb", 1664, "b111264f46d59089d4cf96691c66b637166f5aae5b86719a5b9fe32737cc0169" },
        { "hyph-nn", 1547, "f217dca0e815443bc9feac27d9eb48cf795b3f4f222afacf7f87fb6c2b0e196e" },
        { "hyph-no", 196495, "05a2ac5fbf88bdc78c580e5cb8a158e6aa760d13756604f9523aa99feec3ec65" },
        { "hyph-pl", 34118, "83ddbbd21bc06a44bc4f4a4c49c38782e809cff5f026b764c044daa29e818843" },
        { "hyph-pt", 5487, "c110a39e501db372d1d755e1c64464321a2efa7d8e9617f66001000389b941f2" },
    };

    public static TheoryData<string> Languages => [.. LanguagePatterns.All.Select(entry => entry.Language)];

    [Theory]
    [MemberData(nameof(PinnedFiles))]
    public static void EachFileIsByteForByteTheFileThatWasPublished(string file, int length, string sha256)
    {
        using var packed = Package.GetManifestResourceStream(file + ".tex.gz")!;
        using var whole = new MemoryStream();
        new GZipStream(packed, CompressionMode.Decompress).CopyTo(whole);

        Assert.Equal(length, whole.Length);
        Assert.Equal(sha256, Convert.ToHexStringLower(SHA256.HashData(whole.ToArray())));
        Assert.Equal(Encoding.UTF8.GetString(whole.ToArray()), LanguagePatterns.Read(file));
    }

    /// <summary>No file without its notice, and no notice without its file: in the assembly, the folder, the licence, the README and the notices of the repository.</summary>
    [Fact]
    public static void TheFilesAreThoseThatHaveANotice()
    {
        string[] files = [.. PinnedFiles.Select(row => row.Data.Item1).Order(StringComparer.Ordinal)];
        static IEnumerable<string> Sorted(IEnumerable<string> names) => names.Order(StringComparer.Ordinal);

        Assert.Equal(files, Sorted(LanguagePatterns.All.SelectMany(entry => entry.Files).Distinct()));
        Assert.Equal(Sorted([.. files.Select(file => file + ".tex.gz"), "LICENSE"]), Sorted(Package.GetManifestResourceNames()));
        Assert.Equal(files, Sorted(Directory.GetFiles(Path.Combine(Folder, "patterns", "licenses")).Select(path => Path.GetFileNameWithoutExtension(path))));
        Assert.Equal(files, Regex.Matches(Text("LICENSE"), "^==== (hyph-.*) ====$", RegexOptions.Multiline).Select(found => found.Groups[1].Value));
        string notices = File.ReadAllText(Path.Combine(GuideSamples.RepositoryRoot, "THIRD-PARTY-NOTICES.md"));
        foreach (string list in new[] { Text("README.md"), notices })
            Assert.Equal(files, Sorted(Regex.Matches(list, @"^- (hyph-[a-z0-9-]+): Copyright", RegexOptions.Multiline).Select(found => found.Groups[1].Value)));
    }

    /// <summary>The notice is the top of the file, word for word: who made it, and the licence with its text.</summary>
    [Theory]
    [MemberData(nameof(PinnedFiles))]
    public static void EachNoticeIsWhatTheFileSaysOfItself(string file, int length, string sha256)
    {
        _ = (length, sha256);
        string top = string.Concat(LanguagePatterns.Read(file).Split('\n').TakeWhile(line => line.StartsWith('%')).Select(line => line + "\n"));

        Assert.Equal(top, Text("patterns", "licenses", file + ".txt"));
        Assert.Contains($"==== {file} ====\n\n{top}", Text("LICENSE"));
        Assert.Matches(@"% copyright: Copyright \([cC]\) (19|20)\d\d", top);
        Assert.Matches("Permission is hereby granted, free of charge|Redistribution and use in source and binary forms, with or without|Copying and distribution of this file, with or without modification", top);
        // The lines on makers in the lists are the file's own words.
        string words = Regex.Replace(top, @"[%\s]+", " ");
        foreach (string list in new[] { Text("README.md"), File.ReadAllText(Path.Combine(GuideSamples.RepositoryRoot, "THIRD-PARTY-NOTICES.md")) })
            Assert.Contains(Regex.Match(list, $@"^- {file}: (Copyright.*?)(\. Licence: .*)?\r?$", RegexOptions.Multiline).Groups[1].Value, words);
    }

    [Fact]
    public static void TheLicenceIsInTheAssemblyAndHoldsThatOfTheCode()
    {
        using var reader = new StreamReader(Package.GetManifestResourceStream("LICENSE")!);
        Assert.Equal(Text("LICENSE"), reader.ReadToEnd().ReplaceLineEndings("\n"));
        Assert.Contains("==== The code ====\n\n" + File.ReadAllText(Path.Combine(GuideSamples.RepositoryRoot, "LICENSE")).ReplaceLineEndings("\n"), Text("LICENSE"));
    }

    /// <summary>The least letters on each side are what the file asks for in typesetting, for those with a second file in both.</summary>
    [Fact]
    public static void TheLettersOnEachSideAreThoseOfTheFiles()
    {
        foreach (var entry in LanguagePatterns.All)
        {
            var patterns = LanguagePatterns.For(entry.Language);
            Assert.Equal(entry.Language, patterns.Language);
            foreach (string file in entry.Files)
            {
                var given = Regex.Match(LanguagePatterns.Read(file), @"typesetting:\s*%\s*left:\s*(\d)\s*%\s*right:\s*(\d)");
                Assert.True(given.Success, file);
                Assert.Equal((given.Groups[1].Value, given.Groups[2].Value), ($"{patterns.LettersBefore}", $"{patterns.LettersAfter}"));
            }
        }
    }

    // ---- words ----

    /// <summary>
    /// Everyday words with all the places where a dictionary or the rules of the language divide them. They were written down for this test and not taken from a list.
    /// Not among them: the Danish "medarbejder", which its patterns divide wrongly as "me-darbejder". The guide says so.
    /// </summary>
    private static readonly Dictionary<string, string> Words = new()
    {
        ["da"] = "kon-trakt reg-ning cy-kel ar-bej-de virk-som-hed com-pu-ter vig-tig sam-ar-bej-de in-for-ma-tion kun-de af-ta-le sko-le",
        ["de"] = "Ver-si-che-rung War-tungs-ver-trag Rech-nung Ge-schäfts-füh-rer Zu-cker Fens-ter Stra-ßen-bahn Kran-ken-haus Un-ter-schrift Ar-beit-ge-ber Schiff-fahrt Kün-di-gungs-frist Haus-tür",
        ["en-GB"] = "agree-ment de-part-ment un-der-stand-ing in-form-a-tion com-puter man-age-ment win-dow im-port-ant de-vel-op-ment in-de-pend-ent hap-pi-ness cus-tomer know-ledge",
        ["en-US"] = "agree-ment de-part-ment un-der-stand-ing in-for-ma-tion com-put-er man-age-ment win-dow im-por-tant de-vel-op-ment in-de-pen-dent hap-pi-ness cus-tom-er knowl-edge",
        ["es"] = "or-de-na-dor fac-tu-ra trans-por-te ca-rre-te-ra ca-lle pe-rro ins-truc-ción pro-ble-ma ciu-dad em-pre-sa in-for-ma-ción con-tra-to mu-cha-cho",
        ["fr"] = "or-di-na-teur fac-ture con-trat mai-son bi-cy-clette en-tre-prise im-por-tant mon-tagne ré-pa-ra-tion voi-ture fe-nêtre chan-ger ser-vice",
        ["it"] = "con-trat-to fat-tu-ra bi-ci-clet-ta fi-ne-stra ac-qua ar-ti-co-lo pro-ble-ma in-for-ma-zio-ne que-sto fi-glio mon-ta-gna stra-da quan-do",
        ["nb"] = "kon-trakt reg-ning syk-kel ar-beid virk-som-het vin-du da-ta-ma-skin vik-tig in-for-ma-sjon med-ar-bei-der kun-de av-ta-le sko-le",
        ["nn"] = "kon-trakt rek-ning ar-beid verk-semd vind-au-ge vik-tig in-for-ma-sjon med-ar-bei-dar av-ta-le sko-le sju-ke-hus kom-mu-ne",
        ["no"] = "kon-trakt reg-ning syk-kel ar-beid virk-som-het vin-du da-ta-ma-skin vik-tig in-for-ma-sjon med-ar-bei-der kun-de av-ta-le sko-le",
        ["pl"] = "fak-tu-ra ro-wer kom-pu-ter pra-cow-nik mat-ka sa-mo-chód szko-ła in-for-ma-cja dziew-czy-na War-sza-wa te-le-fon książ-ka",
        ["pt"] = "con-tra-to fa-tu-ra bi-ci-cle-ta car-ro pas-sa-do ca-mi-nho tra-ba-lho pro-ble-ma in-for-ma-ção ex-ce-len-te ja-ne-la em-pre-sa ser-vi-ço",
    };

    private static string Divided(HyphenationPatterns patterns, string word)
    {
        var places = new List<int>();
        patterns.Find(word, places);
        var text = new StringBuilder(word);
        foreach (int place in places.OrderDescending()) text.Insert(place, '-');
        return text.ToString();
    }

    private static HashSet<int> Places(string divided)
    {
        var places = new HashSet<int>();
        for (int i = 0; i < divided.Length; i++) if (divided[i] == '-') places.Add(i - places.Count);
        return places;
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public static void EverydayWordsAreDividedOnlyWhereTheyMayBe(string language)
    {
        var patterns = LanguagePatterns.For(language);
        var wrong = new List<string>();
        int could = 0, are = 0;
        foreach (string word in Words[language].Split(' '))
        {
            string whole = word.Replace("-", ""), found = Divided(patterns, whole);
            var may = Places(word).Where(place => place >= patterns.LettersBefore && whole.Length - place >= patterns.LettersAfter).ToHashSet();
            var divided = Places(found);
            if (!divided.IsSubsetOf(may)) wrong.Add($"{found}, not {word}");
            could += may.Count;
            are += divided.Count(may.Contains);
        }
        Assert.True(wrong.Count == 0, $"{language}: {string.Join("; ", wrong)}");
        // Patterns leave out a place now and then, but not many.
        Assert.True(are * 10 >= could * 8, $"{language}: only {are} of {could} places were found.");
    }

    // ---- which patterns ----

    [Theory]
    [InlineData("de", "de")]
    [InlineData("de-AT", "de")]
    [InlineData("DE-at", "de")]
    [InlineData("pt-BR", "pt")]
    [InlineData("es-419", "es")]
    [InlineData("nb-NO", "nb")]
    [InlineData("nn-NO", "nn")]
    [InlineData("no", "no")]
    [InlineData("en-us", "en-US")]
    [InlineData("en-GB-scotland", "en-GB")]
    public static void ARegionFallsBackToItsLanguage(string asked, string given) => Assert.Equal(given, LanguagePatterns.For(asked).Language);

    [Theory]
    [InlineData("en")]
    [InlineData("EN")]
    public static void EnglishHasToSayWhich(string language)
    {
        var refused = Assert.Throws<ArgumentException>("language", () => LanguagePatterns.For(language));
        Assert.StartsWith($"English words are divided in one way in Britain and in another in the United States, and \"{language}\" does not say which is meant. Take \"en-GB\" or \"en-US\"", refused.Message);
    }

    /// <summary>
    /// A document in Australian English is not told to call itself British. The patterns for "en-GB" do nothing for it, so the message names the way that works: a file read under
    /// the document's own language.
    /// </summary>
    [Theory]
    [InlineData("en-AU")]
    [InlineData("en-CA")]
    [InlineData("en-IE")]
    public static void AnotherEnglishKeepsItsLanguageWithAFileOfItsOwn(string language)
    {
        var refused = Assert.Throws<ArgumentException>("language", () => LanguagePatterns.For(language));
        Assert.Contains($"none for \"{language}\". Read a pattern file that suits it, such as hyph-en-gb.tex, and give its text to new HyphenationPatterns(\"{language}\", text). The document keeps its language.", refused.Message);
        Assert.DoesNotContain("set the Language", refused.Message);

        var british = InNarrowLines(language, LanguagePatterns.For("en-GB"));
        Assert.DoesNotContain('\u00AD', Told(british));
        Assert.Equal(LayoutWarningKind.NoHyphenation, Assert.Single(british.Warnings).Kind);

        var own = InNarrowLines(language, new HyphenationPatterns(language, LanguagePatterns.Read("hyph-en-gb")));
        Assert.Contains('\u00AD', Told(own));
        Assert.Empty(own.Warnings);
        Assert.Equal(language, own.Language);

        static Document InNarrowLines(string language, HyphenationPatterns patterns)
        {
            var doc = new Document { Language = language };
            doc.PageSetup = new PageSetup { Size = new PageSize(180, 400), Margins = new Margins(40) };
            doc.AddSection().AddParagraph("The documentation of international responsibilities is in the understanding of the management department.");
            doc.Hyphenation.Add(patterns);
            return doc;
        }
    }

    [Fact]
    public static void AnotherVersionOfNuxPdfIsNamed()
    {
        Assert.Contains("NuxPdf 1.2.4 and NuxPdf.Hyphenation 1.2.3", LanguagePatterns.SameVersion.WhatIsWrong("1.2.4", "1.2.3")!);
        Assert.Null(LanguagePatterns.SameVersion.WhatIsWrong("1.2.3", "1.2.3"));
        // Nothing is known where a program was trimmed, and then nothing is said.
        Assert.Null(LanguagePatterns.SameVersion.WhatIsWrong(null, "1.2.3"));
        string version = LanguagePatterns.SameVersion.Of(typeof(PdfDocument).Assembly)!;
        Assert.True(version.Length > 0 && !version.Contains('+'), version);
        Assert.Equal(version, LanguagePatterns.SameVersion.Of(Package));
        // The package with another version written into it, beside the NuxPdf of the tests.
        byte[] package = File.ReadAllBytes(Package.Location), written = Encoding.UTF8.GetBytes(version);
        int at = 0, found = 0;
        for (; package.AsSpan(at).IndexOf(written) is >= 0 and var next; at += next + written.Length, found++) package[at + next + written.Length - 1] = (byte)'~';
        Assert.True(found > 0, "the version is in the package");
        var other = new AssemblyLoadContext("another version", isCollectible: true);
        try
        {
            var method = other.LoadFromStream(new MemoryStream(package)).GetType(typeof(LanguagePatterns).FullName!)!.GetMethod(nameof(LanguagePatterns.For))!;
            var refused = Assert.IsType<InvalidOperationException>(Assert.Throws<TargetInvocationException>(() => method.Invoke(null, ["de"])).InnerException);
            Assert.Equal($"The program has NuxPdf {version} and NuxPdf.Hyphenation {version[..^1]}~. They work only in the same version: give both packages the same one in the project.", refused.Message);
        }
        finally { other.Unload(); }
    }

    [Theory]
    [InlineData("nl")]
    [InlineData("sv-SE")]
    [InlineData("dex")]
    public static void ALanguageThatIsMissingIsRefusedWithTheList(string language)
    {
        var refused = Assert.Throws<ArgumentException>("language", () => LanguagePatterns.For(language));
        Assert.StartsWith($"NuxPdf.Hyphenation has no patterns for \"{language}\". It has them for \"da\", \"de\", \"en-GB\", \"en-US\", \"es\", \"fr\", \"it\", \"nb\", \"nn\", \"no\", \"pl\", \"pt\". ", refused.Message);
    }

    [Fact]
    public static void WhatIsNoNameOfALanguageIsRefused()
    {
        Assert.Throws<ArgumentNullException>("language", () => LanguagePatterns.For(null!));
        foreach (string name in new[] { "de_DE", "", "Deutsch!" })
            Assert.StartsWith($"\"{name}\" is no name of a language.", Assert.Throws<ArgumentException>("language", () => LanguagePatterns.For(name)).Message);
    }

    /// <summary>The patterns are read once, and yet what one part of a program sets on its object changes nothing for another.</summary>
    [Fact]
    public static void EachCallerHasLettersOfItsOwn()
    {
        var mine = LanguagePatterns.For("de");
        long before = GC.GetAllocatedBytesForCurrentThread();
        var others = LanguagePatterns.For("de");
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        mine.LettersBefore = 5;

        Assert.Equal("Versi-che-rung", Divided(mine, "Versicherung"));
        Assert.Equal("Ver-si-che-rung", Divided(others, "Versicherung"));
        Assert.Equal((2, 2), (LanguagePatterns.For("de").LettersBefore, LanguagePatterns.For("de").LettersAfter));
        Assert.True(allocated < 20_000, $"The second call allocated {allocated} bytes: the patterns were read or copied again.");
    }

    [Fact]
    public static void ManyThreadsCanAskAtOnce()
    {
        var words = Words.ToDictionary(pair => pair.Key, pair => pair.Value.Split(' ')[0].Replace("-", ""));
        var found = new string[48];
        Parallel.For(0, found.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            string language = LanguagePatterns.All[i % LanguagePatterns.All.Count].Language;
            found[i] = Divided(LanguagePatterns.For(language), words[language]);
        });
        for (int i = 12; i < found.Length; i++) Assert.Equal(found[i % 12], found[i]);
        Assert.Contains("Ver-si-che-rung", found);
    }

    // ---- in a document ----

    [Fact]
    public static void ADocumentIsDividedByThem()
    {
        var doc = new Document { Language = "de-DE" };
        doc.PageSetup = new PageSetup { Size = new PageSize(180, 400), Margins = new Margins(40) };
        doc.AddSection().AddParagraph("Die Instandhaltungsvereinbarung verlängert sich.");
        Assert.DoesNotContain('\u00AD', Told(doc));
        doc.Hyphenation.Add(LanguagePatterns.For("de"));
        Assert.Contains('\u00AD', Told(doc));
        Assert.Empty(doc.Warnings);
    }

    private static string Told(Document doc) => string.Concat(PageContent.Of(RoundTrip(doc.Render()).Pages[0]).Texts.Select(run => run.ActualText ?? run.Value));

    /// <summary>The package is an addition: neither the project of NuxPdf nor its assembly asks for it, and what NuxPdf asks for is its fonts alone.</summary>
    [Fact]
    public static void NuxPdfDoesNotAskForThePackage()
    {
        var project = XDocument.Load(Path.Combine(GuideSamples.RepositoryRoot, "src", "NuxPdf", "NuxPdf.csproj"));
        Assert.DoesNotContain(project.Descendants().Attributes("Include"), include => include.Value.Contains("NuxPdf.Hyphenation", StringComparison.Ordinal));
        Assert.Empty(project.Descendants("PackageReference"));
        Assert.Equal(["NuxPdf.Fonts"], typeof(PdfDocument).Assembly.GetReferencedAssemblies().Select(one => one.Name!).Where(name => !name.StartsWith("System.", StringComparison.Ordinal)));
        Assert.Equal(["NuxPdf"], Package.GetReferencedAssemblies().Select(one => one.Name!).Where(name => !name.StartsWith("System.", StringComparison.Ordinal)));
    }
}
