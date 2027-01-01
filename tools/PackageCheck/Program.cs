// Checks the NuGet packages of a release, seven of them, and the symbols package of each. tools/check-packages.sh runs this
// and says what its arguments are; tools/test-check-packages.sh tests it in CI.
//
// A package is read here with the readers NuGet itself reads it with: the list of its files with
// System.IO.Compression, its description (the .nuspec) with System.Xml. So this program and NuGet
// cannot read two different things out of one file.
//
// What a package may hold is written down below: every file by its exact name, every element and
// every attribute of the description. Whatever is not written down is refused. When a package is
// to hold something new, it is added here in the same pull request.

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using NuxPdf.Tools;

try
{
    Console.WriteLine(Checker.Run(args));
    return 0;
}
catch (Refused refused)
{
    Console.Error.WriteLine($"FAIL: {refused.Message}");
    return 1;
}
catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine($"FAIL: the packages could not be read: {problem.Message}");
    return 1;
}

/// <summary>The packages are not what a release may go out with; the message says why.</summary>
sealed class Refused(string message) : Exception(message);

/// <summary>One of the files of a release, read and found to be shaped as its kind of package is.</summary>
sealed record Package(string File, string Id, bool Symbols, IReadOnlyDictionary<string, byte[]> Entries, string Version, string Commit, IReadOnlyList<IReadOnlyDictionary<string, string>> Dependencies);

static class Checker
{
    const string Usage = "usage: check-packages.sh <folder> [--version <version>] [--commit <commit>] [--repository <folder>]";
    const string Core = "NuxPdf";
    const string Fonts = "NuxPdf.Fonts";
    const string Signing = "NuxPdf.Signing";
    const string Hyphenation = "NuxPdf.Hyphenation";

    // The packages with the fonts of one language, the family of each, whose licence it holds, and what its two files have at the least. Another one is added here.
    static readonly Dictionary<string, (string Family, int Bytes)> FontsOfOneLanguage = new()
    {
        ["NuxPdf.Fonts.Georgian"] = ("NotoSansGeorgian", 71_000), ["NuxPdf.Fonts.Armenian"] = ("NotoSansArmenian", 37_000), ["NuxPdf.Fonts.Amharic"] = ("NotoSansEthiopic", 578_000),
    };

    // Every package, in the order in which a mistake in them is named. tools/packages.txt has them too, for the scripts; this program does not
    // read it, so that a line lost there is found here.
    static readonly string[] Ids = [Core, Fonts, Signing, Hyphenation, .. FontsOfOneLanguage.Keys];

    // The one package of others that a package here may ask for, and the lowest version of it: NuxPdf.Signing uses it, and
    // earlier versions have known faults (docs/working-agreement.md, "Dependencies").
    const string Cms = "System.Security.Cryptography.Pkcs";
    static readonly Version LowestCms = new(10, 0, 13);

    // The builds each package holds. NuxPdf has one for each version of .NET it names, so that Visual Studio and
    // nuget.org show them all. NuxPdf.Fonts has one, which every later .NET takes: a second would double its size.
    // The other packages have one as well.
    static readonly string[] CoreFrameworks = ["net10.0", "net11.0"];
    static readonly string[] OneFramework = ["net10.0"];
    const string ProjectUrl = "https://github.com/nuxtroncode/NuxPdf";
    const int LargestFile = 100_000_000;
    static readonly string[] FontFamilies = ["Arimo", "Cousine", "Tinos"];

    // The pattern files in NuxPdf.Hyphenation.dll. Each has its notice in the package, and all notices are in its LICENSE.
    static readonly string[] PatternFiles =
        ["hyph-da", "hyph-de-1996", "hyph-en-gb", "hyph-en-us", "hyph-es", "hyph-fr", "hyph-it", "hyph-nb", "hyph-nn", "hyph-no", "hyph-pl", "hyph-pt"];

    // The guide. The NuxPdf package holds every page of docs/guide under the same name, and
    // AGENTS.md at its root, which tells an AI assistant that reads the files of an installed
    // package where to start. NuGet copies neither into a project: they are not under content,
    // contentFiles, build or buildTransitive, and nothing under those names is on the list. A page
    // that is added to docs/guide is added here.
    const string Start = "AGENTS.md";

    // The skill that a developer can copy into a project, for an AI assistant that works there. The folder has the name of the skill.
    const string Skill = "skills/nuxpdf/SKILL.md";

    // The notices of others whose data is in the assembly: the widths of the standard fonts, from Adobe, and
    // tables of characters, from Unicode.
    const string Notices = "THIRD-PARTY-NOTICES.md";

    // The licence and the icon, in every package. It is the MIT licence; in NuxPdf.Hyphenation those of the patterns follow it in the same file.
    const string Licence = "LICENSE";
    const string Icon = "nux-pdf-icon-128.png";
    const string Author = "Nuxtron";
    const string Copyright = "Copyright (c) 2026 Nuxtron";
    const string Guide = "docs/guide/";
    static readonly string[] GuidePages =
    [
        "accessibility", "ai-assistants", "barcodes", "blazor-webassembly", "charts", "check-signatures", "comments", "describe-your-pdf", "drawing", "existing-pdfs", "fonts", "forms", "getting-started", "good-documents", "how-nuxpdf-works", "images",
        "index", "labels-and-fixed-positions", "languages", "make-forms", "markdown", "page-setup", "password-protection", "payment-codes", "pdf-a", "read-text", "rebuild-from-an-example", "saving", "signing", "tables", "text-and-paragraphs",
    ];

    // The one file whose name NuGet chooses: the properties every package of this format carries.
    static readonly Regex Properties = new(@"^package/services/metadata/core-properties/(nuget|[0-9a-f]{32})\.psmdcp\z");

    public static string Run(string[] args)
    {
        if (args.Length == 0) throw new Refused(Usage);
        // Each assembly is loaded to see what is public in it, and that takes the .NET it was built for, or a later one.
        if (CoreFrameworks.FirstOrDefault(framework => Version.Parse(framework["net".Length..]).Major > Environment.Version.Major) is { } later)
            throw new Refused($"the package check runs on .NET {Environment.Version} here and has to read a build for {later}: install the .NET {later["net".Length..]} SDK. No package was checked");
        var folder = args[0];
        string? expectedVersion = null, expectedCommit = null, repository = null;
        for (var i = 1; i < args.Length; i += 2)
        {
            var value = i + 1 < args.Length ? args[i + 1] : "";
            switch (args[i])
            {
                case "--version":
                    if (value == "") throw new Refused($"--version needs a version. {Usage}");
                    expectedVersion = value;
                    break;
                case "--commit":
                    if (value == "") throw new Refused($"--commit needs a commit. {Usage}");
                    expectedCommit = value;
                    break;
                case "--repository":
                    if (value == "") throw new Refused($"--repository needs a folder. {Usage}");
                    repository = value;
                    break;
                default:
                    throw new Refused($"unknown argument '{args[i]}'. {Usage}");
            }
        }
        if (expectedCommit != null && !Regex.IsMatch(expectedCommit, @"^[0-9a-f]{40}\z"))
            throw new Refused($"--commit needs the full hash of a commit, 40 characters, not '{expectedCommit}'");
        if (!Directory.Exists(folder)) throw new Refused($"there is no folder {folder}");
        if (repository != null && !Directory.Exists(repository)) throw new Refused($"there is no folder {repository}");

        // Everything in the folder, hidden files and folders too.
        var names = Directory.EnumerateFileSystemEntries(folder, "*", new EnumerationOptions { AttributesToSkip = 0 })
            .Select(path => Path.GetFileName(path)!).Order(StringComparer.Ordinal).ToList();
        var files = Ids.Select(id => names.Where(name => Regex.IsMatch(name, $@"^{Regex.Escape(id)}\.[0-9].*\.nupkg\z")).ToList()).ToList();
        foreach (var (id, found) in Ids.Zip(files))
        {
            if (found.Count != 1) throw new Refused($"expected one {id} package in {folder}, found {found.Count}");
        }

        // What a package is, is written in the .nuspec inside it: nuget.org goes by the id and the
        // version there, whatever the file is called. So both are read from inside, and the file
        // name has to agree.
        var released = Ids.Zip(files, (id, found) => Read(folder, found[0], id, symbols: false)).ToArray();
        Package core = released[0], fonts = released[1], signing = released[2], hyphenation = released[3];
        var ofOneLanguage = released[4..];
        if (released.Any(package => package.Version != core.Version))
            throw new Refused($"the packages have different versions: {string.Join(", ", released.Select(package => $"{package.Id} '{package.Version}'"))}");
        var version = core.Version;
        if (expectedVersion != null && version != expectedVersion)
            throw new Refused($"the packages have version '{version}', expected '{expectedVersion}'");
        // A package is pushed by its file name, so the name has to say what is inside.
        foreach (var package in released)
        {
            if (package.File != $"{package.Id}.{version}.nupkg")
                throw new Refused($"{package.File} holds version '{version}'; its name must be {package.Id}.{version}.nupkg");
        }
        foreach (var package in released) DependsOnWhatItWasBuiltWith(package);

        // The fonts must be inside the assembly itself. Their licence texts are too: see further down.
        var assembly = fonts.Entries[$"lib/{OneFramework[0]}/{Fonts}.dll"];
        foreach (var (package, least) in ofOneLanguage.Select(one => (one, FontsOfOneLanguage[one.Id].Bytes)).Prepend((fonts, 5_000_000)))
        {
            var size = package.Entries[$"lib/{OneFramework[0]}/{package.Id}.dll"].Length;
            if (size < least) throw new Refused($"{package.Id}.dll is only {size} bytes; the font files are not embedded");
        }

        // Each package has a symbols package of the same version beside it. nuget.org takes the two
        // together, and a debugger gets the source files through the links in the symbols.
        var packages = new List<Package>(released);
        foreach (var package in released)
        {
            var file = $"{package.Id}.{version}.snupkg";
            if (!File.Exists(Path.Combine(folder, file)))
                throw new Refused($"the {package.Id} package has no symbols package: there is no {file} in {folder}");
            var symbols = Read(folder, file, package.Id, symbols: true);
            if (symbols.Version != version) throw new Refused($"{file} holds version '{symbols.Version}'");
            DependsOnWhatItWasBuiltWith(symbols);
            packages.Add(symbols);
        }

        // The commit is checked only when the caller names it: a build outside CI records its own.
        if (expectedCommit != null)
        {
            foreach (var package in packages.OrderBy(package => package.Id, StringComparer.Ordinal))
            {
                if (package.Commit != expectedCommit)
                    throw new Refused($"{package.File} records the commit '{package.Commit}', expected '{expectedCommit}'");
            }
            // The source link of a CI build: a file the compiler read under the stand-in folder /_/
            // is at the same path in the repository at that commit. A build outside CI has its own
            // folder there.
            var link = $"\"/_/*\":\"https://raw.githubusercontent.com/{ProjectUrl["https://github.com/".Length..]}/{expectedCommit}/*\"";
            foreach (var package in packages.Where(package => package.Symbols))
            {
                foreach (var framework in Frameworks(package.Id))
                {
                    if (Count(package.Entries[$"lib/{framework}/{package.Id}.pdb"], Encoding.UTF8.GetBytes(link)) == 0)
                        throw new Refused($"the symbols of {package.Id} for {framework} have no source link {link}; were they built by CI from that commit?");
                }
            }
        }

        // With the repository the packages were built in: every file in them that the build made
        // or the repository holds is that file, byte for byte.
        if (repository != null)
        {
            foreach (var package in packages) SameAsBuilt(package, repository);
        }

        // The folder is what gets published, so it holds these files and nothing beside them.
        foreach (var name in names)
        {
            if (!packages.Any(package => package.File == name))
                throw new Refused($"{name} does not belong in {folder}: the folder must hold the {Ids.Length} packages of version {version}, the symbols package of each and nothing else");
        }

        // NuxPdf.dll holds the licence and the notices as well: a program is shipped with it and not with the package.
        foreach (var framework in CoreFrameworks)
        {
            foreach (var text in new[] { Licence, Notices })
            {
                if (Count(core.Entries[$"lib/{framework}/{Core}.dll"], core.Entries[text]) != 1)
                    throw new Refused($"NuxPdf.dll for {framework} does not hold {text} as it is in {core.File}");
            }
        }
        foreach (var package in ofOneLanguage.Prepend(signing).Prepend(fonts))
        {
            if (Hash(core.Entries[Licence]) != Hash(package.Entries[Licence]))
                throw new Refused($"{Licence} in {package.File} is not the one in {core.File}");
        }
        if (Count(signing.Entries[$"lib/{OneFramework[0]}/{Signing}.dll"], signing.Entries[Licence]) != 1)
            throw new Refused($"NuxPdf.Signing.dll does not hold {Licence} as it is in {signing.File}");

        foreach (var package in ofOneLanguage.Prepend(fonts))
        {
            foreach (var (name, text) in package.Entries.Where(entry => entry.Key.StartsWith("licenses/", StringComparison.Ordinal)))
            {
                if (Count(package.Entries[$"lib/{OneFramework[0]}/{package.Id}.dll"], text) != 1) throw new Refused($"{package.Id}.dll does not hold {name} as it is in {package.File}");
            }
        }

        // The patterns have licences of their makers. The one file that NuGet shows holds that of the code and every notice, word for word, and so does the assembly.
        var licence = hyphenation.Entries[Licence];
        if (Count(licence, core.Entries[Licence]) != 1) throw new Refused($"{Licence} in {hyphenation.File} does not hold the one in {core.File}, which is for the code");
        foreach (var file in PatternFiles)
        {
            if (Count(licence, hyphenation.Entries[$"licenses/{file}.txt"]) != 1) throw new Refused($"{Licence} in {hyphenation.File} does not hold licenses/{file}.txt");
        }
        if (Count(hyphenation.Entries[$"lib/{OneFramework[0]}/{Hyphenation}.dll"], licence) != 1)
            throw new Refused($"NuxPdf.Hyphenation.dll does not hold {Licence} as it is in {hyphenation.File}");

        // Each assembly is the build for the folder it lies in. The compiler writes the framework into it.
        foreach (var package in released)
        {
            foreach (var framework in Frameworks(package.Id))
            {
                var name = $"lib/{framework}/{package.Id}.dll";
                if (Count(package.Entries[name], Encoding.UTF8.GetBytes($".NETCoreApp,Version=v{framework["net".Length..]}")) == 0)
                    throw new Refused($"{name} in {package.File} was not built for {framework}");
            }
        }

        foreach (var framework in CoreFrameworks) DescribesWhatIsPublic(core, framework, assembly);
        // Of Microsoft's package nothing is public here, so it is not needed to read this one.
        DescribesWhatIsPublic(signing, OneFramework[0], assembly, core.Entries[$"lib/{OneFramework[0]}/{Core}.dll"]);
        DescribesWhatIsPublic(hyphenation, OneFramework[0], assembly, core.Entries[$"lib/{OneFramework[0]}/{Core}.dll"]);
        foreach (var package in ofOneLanguage) DescribesWhatIsPublic(package, OneFramework[0], assembly, core.Entries[$"lib/{OneFramework[0]}/{Core}.dll"]);
        // Each file names all that is public in its build, so builds with the same file have the same public names.
        var described = core.Entries[$"lib/{CoreFrameworks[0]}/{Core}.xml"];
        foreach (var framework in CoreFrameworks[1..])
        {
            if (!core.Entries[$"lib/{framework}/{Core}.xml"].AsSpan().SequenceEqual(described))
                throw new Refused($"lib/{framework}/{Core}.xml in {core.File} is not the same as for {CoreFrameworks[0]}: every build has the same public names and descriptions");
        }

        return $"Packages OK: NuxPdf {version} (MIT) depends on exactly NuxPdf.Fonts {version} (OFL-1.1 AND MIT), NuxPdf.Signing {version} (MIT) on exactly NuxPdf {version} and on {Cms}, NuxPdf.Hyphenation {version} (licences in a file) on exactly NuxPdf {version}, {string.Join(", ", FontsOfOneLanguage.Keys.Select(id => $"{id} {version}"))} (each OFL-1.1 AND MIT) on exactly NuxPdf {version}, all with symbols"
            + $", NuxPdf has a build for {string.Join(" and one for ", CoreFrameworks)}"
            + $", and NuxPdf holds the {GuidePages.Length} pages of the guide"
            + (expectedCommit != null ? $", built from commit {expectedCommit}" : "")
            + (repository != null ? ", and what they hold is what the build made" : "")
            + ".";
    }

    /// <summary>
    /// The documentation file describes what a program can use, all of it and nothing else: an AI assistant that
    /// reads it writes programs with what it finds there. NuxPdf.Fonts has nothing public, and no such file.
    /// </summary>
    static void DescribesWhatIsPublic(Package package, string framework, params byte[][] others)
    {
        var name = $"lib/{framework}/{package.Id}";
        try
        {
            var members = PublicMembers.Of(package.Entries[name + ".dll"], others);
            if (members.WrongWith(XDocument.Load(new MemoryStream(package.Entries[name + ".xml"])), package.Id + ".") is { } wrong)
                throw new Refused($"{name}.xml in {package.File} {wrong}");
        }
        catch (Exception problem) when (problem is XmlException or BadImageFormatException)
        {
            throw new Refused($"{name}.xml in {package.File} cannot be compared with the assembly: {problem.Message}");
        }
    }

    /// <summary>What NuxPdf asks of NuxPdf.Fonts, and the packages beside it of NuxPdf, in the package and in its symbols package alike.</summary>
    static void DependsOnWhatItWasBuiltWith(Package package)
    {
        var version = package.Version;
        var needed = package.Id == Core ? Fonts : Core;
        foreach (var asked in package.Dependencies) // none in NuxPdf.Fonts, which asks for nothing
        {
            if (package.Id == Signing && asked["id"] == Cms)
            {
                // Three numbers and nothing else: that version or a later one, and no preview.
                if (!Regex.IsMatch(asked["version"], @"^[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}\z") || Version.Parse(asked["version"]) < LowestCms)
                    throw new Refused($"{package.File} asks for {Cms} '{asked["version"]}'. It has to be {LowestCms} or later: versions before that have known faults");
            }
            else if (asked["id"] != needed || asked["version"] != $"[{version}]")
                throw new Refused($"{package.File} must depend on exactly {needed} {version}, written version=\"[{version}]\"");
            if (asked["exclude"] != "Build,Analyzers")
                throw new Refused($"{package.File} must take everything of {asked["id"]} that a project needs: exclude=\"Build,Analyzers\", not exclude=\"{asked["exclude"]}\"");
        }
    }

    static string[] Frameworks(string id) => id == Core ? CoreFrameworks : OneFramework;

    /// <summary>The files a package of this kind holds, beside the one NuGet names itself. Nothing else may be in it.</summary>
    static string[] Expected(string id, bool symbols)
    {
        var names = new List<string> { "_rels/.rels", $"{id}.nuspec", "[Content_Types].xml" };
        if (symbols)
        {
            names.AddRange(Frameworks(id).Select(framework => $"lib/{framework}/{id}.pdb"));
        }
        else
        {
            names.Add("README.md");
            names.Add(Licence);
            names.Add(Icon);
            names.AddRange(Frameworks(id).Select(framework => $"lib/{framework}/{id}.dll"));
            if (id == Core)
            {
                names.AddRange(CoreFrameworks.Select(framework => $"lib/{framework}/{id}.xml"));
                names.Add(Start);
                names.Add(Skill);
                names.Add(Notices);
                names.AddRange(GuidePages.Select(page => $"{Guide}{page}.md"));
            }
            if (id is Signing or Hyphenation || FontsOfOneLanguage.ContainsKey(id)) names.Add($"lib/{OneFramework[0]}/{id}.xml");
            if (id == Hyphenation) names.AddRange(PatternFiles.Select(file => $"licenses/{file}.txt"));
            if (id == Fonts) names.AddRange(FontFamilies.Select(family => $"licenses/OFL-{family}.txt"));
            if (FontsOfOneLanguage.TryGetValue(id, out var ofLanguage)) names.Add($"licenses/OFL-{ofLanguage.Family}.txt");
        }
        return [.. names];
    }

    static Package Read(string folder, string file, string id, bool symbols)
    {
        var kind = symbols ? $"the symbols package of {id}" : $"the {id} package";
        var expected = Expected(id, symbols);
        var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        try
        {
            using var archive = ZipFile.OpenRead(Path.Combine(folder, file));
            foreach (var entry in archive.Entries)
            {
                var name = entry.FullName;
                if (!expected.Contains(name) && !Properties.IsMatch(name))
                    throw new Refused($"{file} holds '{name}', which does not belong in {kind}. It holds {string.Join(", ", expected)}, one .psmdcp file under package/services/metadata/core-properties/, and nothing else");
                if (entries.ContainsKey(name)) throw new Refused($"{file} holds '{name}' more than once");
                entries.Add(name, Content(file, entry));
            }
        }
        catch (InvalidDataException problem)
        {
            throw new Refused($"{file} is not a zip file that can be read: {problem.Message}");
        }
        foreach (var name in expected)
        {
            if (!entries.TryGetValue(name, out var content)) throw new Refused($"{file} has no {name}");
            if (content.Length == 0) throw new Refused($"{file} holds an empty {name}");
        }
        var properties = entries.Keys.Count(name => Properties.IsMatch(name));
        if (properties != 1) throw new Refused($"{file} holds {properties} .psmdcp files, expected 1");

        // The description, element by element.
        var what = $"{id}.nuspec in {file}";
        var metadata = Metadata(what, entries[$"{id}.nuspec"]);
        // First of all, which package it says it is: that is the mistake to name when it is another's.
        var ids = metadata.Elements().Where(element => element.Name.LocalName == "id").ToList();
        if (ids.Count == 1 && ids[0].Value != id) throw new Refused($"{file} holds the package '{ids[0].Value}', expected '{id}'");
        var names = new List<string> { "id", "version", "projectUrl", "description", "tags", "copyright", "repository", "dependencies" };
        names.AddRange(symbols ? ["packageTypes"] : ["authors", "license", "licenseUrl", "readme", "icon"]);
        var parts = Children(what, metadata, [.. names]);

        // The elements that hold words and nothing else.
        foreach (var name in new[] { "id", "version", "projectUrl", "description", "tags", "authors", "licenseUrl", "readme", "icon", "copyright" })
        {
            if (!parts.TryGetValue(name, out var element)) continue;
            Attributes(what, element);
            if (element.HasElements) throw new Refused($"{what}: <{name}> holds elements, not words");
            if (string.IsNullOrWhiteSpace(element.Value)) throw new Refused($"{what}: <{name}> is empty");
        }
        var version = parts["version"].Value;
        if (parts["projectUrl"].Value != ProjectUrl)
            throw new Refused($"{what}: the project is at '{parts["projectUrl"].Value}', expected '{ProjectUrl}'");

        // The fonts and the patterns belong to others, who stand before the one for the few lines of code.
        var ofOthers = id is Fonts or Hyphenation || FontsOfOneLanguage.ContainsKey(id);
        var copyright = parts["copyright"].Value;
        if (!ofOthers ? copyright != Copyright : !copyright.EndsWith($" Code: {Copyright}.", StringComparison.Ordinal))
            throw new Refused($"{what}: the copyright is '{copyright}', expected '{Copyright}'{(!ofOthers ? "" : " for the code, at the end")}");

        if (symbols)
        {
            Attributes(what, parts["packageTypes"]);
            var type = Children(what, parts["packageTypes"], "packageType")["packageType"];
            if (Attributes(what, type, "name")["name"] != "SymbolsPackage" || type.Nodes().Any())
                throw new Refused($"{file} is not a symbols package");
        }
        else
        {
            var expression = id == Fonts || FontsOfOneLanguage.ContainsKey(id) ? "OFL-1.1 AND MIT" : "MIT";
            var license = parts["license"];
            // NuGet takes a name of a licence or a file. The patterns have licences without a standard name, so theirs is a file.
            if (id == Hyphenation)
            {
                if (Attributes(what, license, "type")["type"] != "file" || license.HasElements || license.Value != Licence)
                    throw new Refused($"the NuxPdf.Hyphenation package must give its licences as the file {Licence}");
            }
            else if (Attributes(what, license, "type")["type"] != "expression" || license.HasElements || license.Value != expression)
            {
                throw new Refused(expression == "MIT"
                    ? $"the {id} package must be licensed MIT and nothing else"
                    : $"the {id} package must be licensed '{expression}'");
            }
            // The second is what dotnet pack writes for a file: NuGet shows the file then.
            var address = id != Hyphenation ? "https://licenses.nuget.org/" + Uri.EscapeDataString(expression) : "https://aka.ms/deprecateLicenseUrl";
            if (parts["licenseUrl"].Value != address)
                throw new Refused($"{what}: the licence is at '{parts["licenseUrl"].Value}', expected '{address}'");
            if (parts["readme"].Value != "README.md")
                throw new Refused($"{what}: the readme is '{parts["readme"].Value}', expected 'README.md'");
            if (parts["icon"].Value != Icon)
                throw new Refused($"{what}: the icon is '{parts["icon"].Value}', expected '{Icon}'");
            if (parts["authors"].Value != Author)
                throw new Refused($"{what}: the author is '{parts["authors"].Value}', expected '{Author}'");
        }

        // Where the package comes from. A build outside a git repository records no commit.
        var from = Attributes(what, parts["repository"], ["type", "url"], "branch", "commit");
        if (parts["repository"].Nodes().Any() || from["type"] != "git" || from["url"] != ProjectUrl)
            throw new Refused($"{what}: the repository must be the git repository at {ProjectUrl}");
        var commit = from.GetValueOrDefault("commit", "");
        if (commit != "" && !Regex.IsMatch(commit, @"^[0-9a-f]{40}\z"))
            throw new Refused($"{file} records the commit '{commit}', which is not the full hash of a commit");

        // NuxPdf uses a class that NuxPdf.Fonts keeps internal, so it asks for exactly the
        // NuxPdf.Fonts it was built with: [1.2.3] in the package. A plain 1.2.3 would mean "1.2.3
        // or later". Nothing else may be asked for, and nothing may be held back from the fonts:
        // exclude="Build,Analyzers" is what dotnet pack writes, and an include or another exclude
        // could keep the fonts away from the projects that use NuxPdf. The other packages ask for exactly their NuxPdf
        // in the same way, NuxPdf.Signing for Microsoft's package too. DependsOnWhatItWasBuiltWith looks at what is asked for.
        var dependencies = parts["dependencies"];
        Attributes(what, dependencies);
        // One group for each build and no other: these groups are what Visual Studio and nuget.org show as the
        // frameworks of the package.
        if (dependencies.Nodes().Any(node => node is XText words ? !string.IsNullOrWhiteSpace(words.Value) : node is not XElement { Name.LocalName: "group" }))
            throw new Refused($"{what}: <dependencies> holds something that is not a <group>");
        var groups = dependencies.Elements().ToList();
        var given = groups.Select(group => Attributes(what, group, "targetFramework")["targetFramework"]).ToList();
        if (!given.Order(StringComparer.Ordinal).SequenceEqual(Frameworks(id)))
            throw new Refused($"{what}: the dependencies must be for {string.Join(" and ", Frameworks(id))}, each once, and for nothing else. They are for {string.Join(", ", given)}");
        var asked = new List<IReadOnlyDictionary<string, string>>();
        foreach (var (group, framework) in groups.Zip(given))
        {
            var count = group.Descendants().Count(element => element.Name.LocalName == "dependency");
            if (id == Fonts && count != 0) throw new Refused("the NuxPdf.Fonts package must have no dependencies");
            if (id == Core && count != 1) throw new Refused($"the NuxPdf package must have exactly one dependency for {framework}, found {count}");
            if ((id == Hyphenation || FontsOfOneLanguage.ContainsKey(id)) && count != 1) throw new Refused($"the {id} package must have exactly one dependency, NuxPdf, found {count}");
            if (id == Signing && count != 2) throw new Refused($"the NuxPdf.Signing package must have exactly two dependencies, NuxPdf and {Cms}, found {count}");
            if (id == Signing)
            {
                Attributes(what, group, "targetFramework");
                if (group.Nodes().Any(node => node is XText words ? !string.IsNullOrWhiteSpace(words.Value) : node is not XElement { Name.LocalName: "dependency" }))
                    throw new Refused($"{what}: <group> holds something that is not a <dependency>");
                if (group.Elements().Select(one => one.Attribute("id")?.Value).Distinct().Count() != 2) throw new Refused($"{what}: one package is asked for twice");
            }
            else Children(what, group, id == Fonts ? [] : ["dependency"]);
            foreach (var dependency in group.Elements())
            {
                asked.Add(Attributes(what, dependency, "id", "version", "exclude"));
                if (dependency.Nodes().Any()) throw new Refused($"{what}: <dependency> holds something, and dotnet pack writes it empty");
            }
        }

        return new Package(file, id, symbols, entries, version, commit, asked);
    }

    /// <summary>Reads a .nuspec as XML and returns its one metadata element. A .nuspec that holds anything dotnet pack does not write is refused.</summary>
    static XElement Metadata(string what, byte[] nuspec)
    {
        XDocument document;
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(nuspec), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            document = XDocument.Load(reader);
        }
        catch (XmlException problem)
        {
            throw new Refused($"{what} is not XML that can be read: {problem.Message}");
        }

        // A comment or a CDATA section can hold what looks like an element to a reader that goes by
        // the letters, and dotnet pack writes neither.
        foreach (var node in document.DescendantNodes())
        {
            var odd = node switch
            {
                XComment => "a comment",
                XProcessingInstruction => "a processing instruction",
                XCData => "a CDATA section",
                XDocumentType => "a document type",
                _ => null,
            };
            if (odd != null) throw new Refused($"{what} holds {odd}, which dotnet pack does not write");
        }

        var root = document.Root!;
        var space = root.Name.Namespace;
        if (root.Name.LocalName != "package" || !Regex.IsMatch(space.NamespaceName, @"^http://schemas\.microsoft\.com/packaging/20[0-9]{2}/[0-9]{2}/nuspec\.xsd\z"))
            throw new Refused($"{what} does not start with the <package> element of a NuGet package");
        foreach (var element in root.DescendantsAndSelf())
        {
            if (element.Name.Namespace != space)
                throw new Refused($"{what} holds <{element.Name.LocalName}> in another namespace than its <package> element");
            foreach (var attribute in element.Attributes())
            {
                // One namespace is declared: the package's own, as the default, on <package>. No
                // prefix is declared anywhere, and the default is not declared again further in.
                if (attribute.IsNamespaceDeclaration)
                {
                    if (element != root || attribute.Name != "xmlns")
                        throw new Refused($"{what}: <{element.Name.LocalName}> declares a namespace, {attribute.Name.LocalName}=\"{attribute.Value}\". dotnet pack declares one, the package's own, on <package>");
                }
                // An attribute has a plain name, in no namespace: that is how dotnet pack writes every
                // one of them. xml:space and xml:lang need no declaration, and are refused here too.
                else if (attribute.Name.Namespace != XNamespace.None)
                {
                    throw new Refused($"{what}: <{element.Name.LocalName}> has the attribute '{attribute.Name.LocalName}' in the namespace {attribute.Name.NamespaceName}. dotnet pack writes attributes without a namespace");
                }
            }
        }
        Attributes(what, root);
        var metadata = Children(what, root, "metadata")["metadata"];
        Attributes(what, metadata);
        return metadata;
    }

    /// <summary>The elements inside an element. They must be the ones named, each once, with no words between them.</summary>
    static IReadOnlyDictionary<string, XElement> Children(string what, XElement parent, params string[] names)
    {
        var holder = parent.Name.LocalName;
        if (parent.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
            throw new Refused($"{what}: <{holder}> holds words between its elements");
        var found = new Dictionary<string, XElement>(StringComparer.Ordinal);
        foreach (var child in parent.Elements())
        {
            var name = child.Name.LocalName;
            if (!names.Contains(name))
                throw new Refused($"{what}: <{holder}> holds <{name}>, which does not belong there in this package");
            var count = parent.Elements().Count(element => element.Name.LocalName == name);
            if (count != 1) throw new Refused($"{what}: <{holder}> must hold <{name}> once. It holds {count}");
            found.Add(name, child);
        }
        foreach (var name in names)
        {
            if (!found.ContainsKey(name)) throw new Refused($"{what}: <{holder}> has no <{name}>");
        }
        return found;
    }

    /// <summary>The attributes of an element. It must have the required ones, may have the optional ones, and no other.</summary>
    static IReadOnlyDictionary<string, string> Attributes(string what, XElement element, string[] required, params string[] optional)
    {
        var found = element.Attributes().Where(attribute => !attribute.IsNamespaceDeclaration)
            .ToDictionary(attribute => attribute.Name.LocalName, attribute => attribute.Value, StringComparer.Ordinal);
        foreach (var name in found.Keys)
        {
            if (!required.Contains(name) && !optional.Contains(name))
                throw new Refused($"{what}: <{element.Name.LocalName}> has the attribute '{name}', which does not belong there in this package");
        }
        foreach (var name in required)
        {
            if (!found.ContainsKey(name)) throw new Refused($"{what}: <{element.Name.LocalName}> has no attribute '{name}'");
        }
        return found;
    }

    /// <summary>The attributes of an element that must have exactly these.</summary>
    static IReadOnlyDictionary<string, string> Attributes(string what, XElement element, params string[] required) =>
        Attributes(what, element, required, []);

    /// <summary>Compares what the build made, and what the repository holds, with what is in the package.</summary>
    static void SameAsBuilt(Package package, string repository)
    {
        var project = Path.Combine(repository, "src", package.Id);
        foreach (var (name, content) in package.Entries.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            string source;
            if (name.Split('/') is ["lib", var framework, var file])
                source = Path.Combine(project, "bin", "Release", framework, file);
            else if (name.StartsWith("licenses/", StringComparison.Ordinal))
                source = Path.Combine(project, package.Id == Hyphenation ? "patterns" : "fonts", "licenses", name["licenses/".Length..]);
            else if (name == "README.md")
                source = package.Id == Core ? Path.Combine(repository, "README.md") : Path.Combine(project, "README.md");
            else if (name is Start or Skill)
                source = Path.Combine([repository, "docs", "package", .. name.Split('/')]);
            else if (name is Notices or Licence)
                source = package.Id == Hyphenation ? Path.Combine(project, name) : Path.Combine(repository, name);
            else if (name == Icon)
                source = Path.Combine(repository, "src", Icon);
            else if (name.StartsWith(Guide, StringComparison.Ordinal))
                source = Path.Combine(repository, "docs", "guide", name[Guide.Length..]);
            else
                continue; // the description, read above, and the three files NuGet writes for the format
            if (!File.Exists(source))
                throw new Refused($"{name} in {package.File} cannot be compared with what the build made: there is no {source}");
            var packed = Hash(content);
            var built = Hash(File.ReadAllBytes(source));
            if (packed != built)
                throw new Refused($"{name} in {package.File} is not the file the build made: SHA-256 {packed} in the package, {built} in {source}");
        }

        // The other way round for the guide: whatever lies in docs/guide of the repository is in
        // the package. A file there that is no page stops here, and so does a page that was not packed.
        if (package.Id != Core || package.Symbols) return;
        var guide = Path.Combine(repository, "docs", "guide");
        if (!Directory.Exists(guide)) throw new Refused($"the guide in {package.File} cannot be compared with the repository: there is no {guide}");
        foreach (var name in Directory.EnumerateFileSystemEntries(guide, "*", new EnumerationOptions { AttributesToSkip = 0 })
            .Select(path => Path.GetFileName(path)!).Order(StringComparer.Ordinal))
        {
            if (!package.Entries.ContainsKey(Guide + name))
                throw new Refused($"docs/guide in the repository holds '{name}', and {package.File} has no {Guide}{name}. The package holds every page of the guide, and docs/guide holds nothing but pages");
        }
    }

    static byte[] Content(string file, ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var memory = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            memory.Write(buffer, 0, read);
            if (memory.Length > LargestFile) throw new Refused($"{file} holds '{entry.FullName}', which is larger than {LargestFile} bytes");
        }
        return memory.ToArray();
    }

    static string Hash(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    static int Count(ReadOnlySpan<byte> content, ReadOnlySpan<byte> words)
    {
        var count = 0;
        for (var at = content.IndexOf(words); at >= 0;)
        {
            count++;
            content = content[(at + words.Length)..];
            at = content.IndexOf(words);
        }
        return count;
    }
}
