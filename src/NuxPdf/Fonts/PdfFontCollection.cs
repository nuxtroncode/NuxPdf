using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text;
using NuxPdf.Fonts;
using NuxPdf.Layout;

namespace NuxPdf;

/// <summary>
/// The fonts of an application, by family name. Make one when the application starts, register its font
/// files, and keep it. <see cref="GetFamily"/> then gives a family by its name, with the regular, bold, italic
/// and bold italic faces chosen from what the fonts say about themselves.
/// </summary>
/// <remarks>
/// <para>
/// A collection is an ordinary object: nothing is kept for the whole process, and two collections know nothing
/// of each other. Every method and property can be used from any number of threads at the same time, also
/// while fonts are being registered and while documents are being made with its fonts. Asking for a font
/// waits for nothing: not for a registration that is under way, and not for another thread that asks.
/// </para>
/// <para>
/// <b>What is read, and when.</b> Registering a file or a resource reads its names and its style, and
/// checks the tables that text is measured and drawn through: the character map, the index of the glyphs,
/// the kerning and the character identifiers of a CID-keyed font. So a font that is registered is one that can be loaded, and a file that is damaged
/// there is refused when it is registered, not when it is first used. The outlines of the glyphs, which
/// are most of a font, are not read. A font is loaded the first time one of its faces is used, and only once: every family and every
/// thread gets the same <see cref="PdfFontFace"/> from then on, so a document embeds the font once however
/// often the family is asked for. The files therefore have to stay where they are, and as they are, for as
/// long as the collection is in use: what is loaded is the font that was registered, and a file that holds
/// anything else by then, another version of the font included, makes that first use throw
/// <see cref="IOException"/>. A font that is registered from bytes or from a stream is kept in memory from
/// the start.
/// </para>
/// <para>
/// <b>Names.</b> A family is asked for by the name its fonts give it: the typographic family name where a font
/// has one, otherwise its ordinary family name. A font that spells its names for several systems and
/// languages is known by one spelling of each: the one for Windows in US English, or the nearest to it that
/// the font has. Upper and lower case make no difference, nor do spaces before and after the name. The fonts that come with NuxPdf are in every collection under the names Arimo, Tinos,
/// Cousine, Helvetica, Times and Courier. A font that is registered under one of these names takes the place
/// of the one that comes with NuxPdf, in this collection only.
/// </para>
/// <para>
/// <b>Which face is which.</b> A family may have condensed or expanded faces beside those of normal width.
/// Its four faces are taken from one width: the one nearest to normal among the widths that have an upright
/// face of an ordinary weight (300 to 500), or the one nearest to normal of all when no width has such a
/// face; of two widths that are equally near to normal, the narrower. Of the faces of that width, regular is the upright one whose weight is nearest to 400, and bold is
/// the upright one nearest to 700 among those that are heavier than regular and at least 600 (semi-bold).
/// Italic and bold italic are chosen from the italic faces in the same way: italic is the one nearest to
/// regular in weight, bold italic the one nearest to bold among those heavy enough to be bold. A face that
/// its font marks as bold counts as 700 at least. Of two faces that are equally near, the heavier one wins,
/// then one of the four its font lists under the family name, then the one that was registered first. A
/// style the family has no face for is imitated, as it is for any <see cref="PdfFontFamily"/>: bold by
/// thickening, italic by slanting. A face that is semi-bold or heavier, with nothing heavier beside it, is
/// its own bold face and is not thickened. A font with all weights in one file (a variable font) is a regular face of the
/// weight 400 and a bold one of 700, or the nearest to these that it has.
/// </para>
/// <para>
/// <b>The other faces</b> of a family with more than four, such as Light, Medium, Black or Condensed, are
/// families of their own under the name their font gives them: <c>GetFamily("Noto Sans Light")</c> has the
/// light face as its regular one and the light italic face as its italic one. The full name of a single
/// face, such as "Noto Sans Light Italic" or "Arimo Bold", and its PostScript name are names too. For any
/// other combination, get the faces with <see cref="GetFace"/> and put them together with
/// <c>new PdfFontFamily(regular, bold, italic, boldItalic)</c>.
/// </para>
/// <para>
/// <b>One font under a name.</b> A file that is registered again is not read again, and a font that is the
/// same as one that is registered already, wherever it comes from, is left out without a word: the first one
/// stays. A different font that has a name of a registered one is never dropped silently, and never takes
/// its place: <see cref="AddFile"/>, <see cref="AddBytes"/> and <see cref="AddStream"/> throw, and
/// <see cref="AddFolder"/> and <see cref="AddResources"/> list it in <see cref="SkippedFiles"/>. The names
/// that count are those by which one face is asked for: family and style together, the full name and the
/// PostScript name. So two versions of one font clash, and so do two fonts that share only a PostScript
/// name. Two fonts are the same font when their lists of tables, with the length and checksum of each
/// table, their header and style tables and their names are the same.
/// </para>
/// <para>
/// <b>Limits.</b> What it costs to register a font is bounded, whatever its file says, so that a damaged or
/// hostile file among an application's fonts cannot hold it up. A collection file (.ttc, .otc) of more than
/// 4,096 fonts, a font of more than 256 tables, and a font whose family, style, full or PostScript name is
/// longer than 512 bytes (256 characters) are refused as fonts that cannot be used: the single-font methods
/// throw <see cref="PdfNotSupportedException"/> with the limit in the message, the others list the file in
/// <see cref="SkippedFiles"/>. Of a font's name records the first 4,096 are looked at; a name that only a
/// later record holds is not found. Entries of a collection file that point at the same font are one font.
/// The tables that are checked are read once each, however many fonts of a collection file share them, and
/// a collection file whose fonts lay their tables over one another, so that checking them would read more
/// than four times the length of the file, is refused. A table that is damaged, such as a character map
/// whose ranges repeat, or kerning that claims more classes of glyphs than its table has room for, is
/// refused with what was found in the message.
/// </para>
/// </remarks>
public sealed class PdfFontCollection
{
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    // The same file is known by its path. Only Windows is sure to take two spellings that differ in case for one file.
    private static readonly StringComparer Paths = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static readonly string[] FontFileEndings = [".ttf", ".otf", ".ttc", ".otc", ".woff", ".woff2"];

    /// <summary>The families that come with NuxPdf. They are asked for when their name is, not before.</summary>
    private static readonly (string Name, Func<PdfFontFamily> Family)[] BuiltIn =
    [
        ("Arimo", () => PdfFontFamily.Arimo), ("Tinos", () => PdfFontFamily.Tinos), ("Cousine", () => PdfFontFamily.Cousine),
        ("Helvetica", () => PdfFontFamily.Helvetica), ("Times", () => PdfFontFamily.Times), ("Courier", () => PdfFontFamily.Courier),
    ];
    private static readonly Dictionary<string, int> BuiltInFamilies = BuiltIn.Select((builtIn, index) => (builtIn.Name, index)).ToDictionary(pair => pair.Name, pair => pair.index, Names);
    /// <summary>The names of the single faces of the built-in families: "Arimo Bold", "Arimo-Bold", "Times-Roman".</summary>
    private static readonly Dictionary<string, (int Family, bool Bold, bool Italic)> BuiltInFaces = NamesOfBuiltInFaces();
    /// <summary>The families of one built-in face that were asked for so far: four for each built-in family.</summary>
    private static readonly PdfFontFamily?[] BuiltInFaceFamilies = new PdfFontFamily?[BuiltIn.Length * 4];
    private const string BuiltInStyles = "Regular, Bold, Italic, Bold Italic";

    /// <summary>
    /// Fonts that most computers have, and the built-in family with the same character widths. With each, the
    /// ways its name starts when it is written without spaces, in upper case: "TIMESNEWROMANPS" is how its
    /// PostScript names start. The longer comes first.
    /// </summary>
    private static readonly (string Installed, string[] Starts, string BuiltIn)[] SameWidths =
    [
        ("Arial", ["ARIAL"], "Arimo"), ("Times New Roman", ["TIMESNEWROMANPS", "TIMESNEWROMAN"], "Tinos"),
        ("Courier New", ["COURIERNEWPS", "COURIERNEW"], "Cousine"),
    ];
    /// <summary>What may follow the name of such a font: one of the four styles its family has. The longer comes first.</summary>
    private static readonly string[] TheFourStyles = ["BOLDITALIC", "BOLDOBLIQUE", "REGULAR", "ROMAN", "BOLD", "ITALIC", "OBLIQUE", ""];

    /// <summary>
    /// The words that the names of styles are made of, in upper case: "Semi Bold Condensed Italic". No word is
    /// the start of another. A name that goes on after a family name with other words, as "Helvetica Neue" does,
    /// is another family and not a style of that one.
    /// </summary>
    private static readonly string[] StyleWords =
    [
        "HAIRLINE", "THIN", "EXTRA", "ULTRA", "SEMI", "DEMI", "LIGHT", "REGULAR", "ROMAN", "NORMAL", "BOOK", "MEDIUM", "BOLD", "HEAVY", "BLACK",
        "ITALIC", "OBLIQUE", "SLANTED", "UPRIGHT", "CONDENSED", "COMPRESSED", "NARROW", "EXTENDED", "EXPANDED", "WIDE",
    ];

    // What the collection holds is one object that never changes. Registering makes a new one and puts it here;
    // asking reads the one that is here at that moment, without a lock. Only registrations wait for one another.
    private readonly object _registering = new();
    private Table _table = Table.Empty;

    /// <summary>Makes a collection that knows the fonts that come with NuxPdf and nothing else yet.</summary>
    public PdfFontCollection() { }

    // ---- registering ------------------------------------------------------------------------

    /// <summary>
    /// Registers a font file: TrueType (.ttf), OpenType (.otf) or a collection (.ttc, .otc), of which every
    /// font is registered. Family name and style are read from the font. Only its names are read now; the
    /// font is loaded when it is first used, so the file has to stay where it is.
    /// </summary>
    /// <returns>This collection, so that calls can follow one another.</returns>
    /// <exception cref="FileNotFoundException">There is no such file.</exception>
    /// <exception cref="ArgumentException">The path is a folder. <see cref="AddFolder"/> is for folders.</exception>
    /// <exception cref="IOException">The file cannot be read, for example because another program has it open for writing.</exception>
    /// <exception cref="UnauthorizedAccessException">The file may not be read.</exception>
    /// <exception cref="PdfNotSupportedException">
    /// The file is not a font that can be used: it is empty, damaged, of another format, a collection of fonts
    /// with PostScript outlines (most .otc files are; use the single .otf files), beyond one of the limits
    /// in the remarks of <see cref="PdfFontCollection"/>, or its licence flags forbid embedding. The message names
    /// the file and the reason, and nothing of the file is registered.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The file holds a font that has a name of one that is registered already, and the two are not the same
    /// font. The message names both, and nothing of the file is registered.
    /// </exception>
    public PdfFontCollection AddFile(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string file = Path.GetFullPath(path);
        if (Volatile.Read(ref _table).Files.Contains(file)) return this;
        if (Directory.Exists(file)) throw new ArgumentException($"'{file}' is a folder, not a font file. {nameof(AddFolder)} registers every font in a folder.", nameof(path));
        if (!File.Exists(file)) throw new FileNotFoundException($"The font file '{file}' does not exist.", file);
        var source = new FontSource.OfFile(file);
        List<FontDescription> fonts;
        try { fonts = source.Describe(); }
        catch (PdfNotSupportedException e) { throw new PdfNotSupportedException($"{source.Is} not a font that can be used: {e.Message}", e); }
        Register([new Candidate(source, fonts, null)], skipWhatCannotBeUsed: false);
        return this;
    }

    /// <summary>
    /// Registers every font file in a folder: the files that end in .ttf, .otf, .ttc or .otc. Sub-folders are
    /// left out unless <paramref name="includeSubfolders"/> is true. The names of the fonts are read now, and
    /// the tables they are used through are checked; a font is loaded when it is first used, so the files have
    /// to stay where they are.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A font file that cannot be used does not stop the others: it is left out, and
    /// <see cref="SkippedFiles"/> says which files were left out and why. So is a file that holds a different
    /// font under a name of one that is registered already, or of one in a file before it. A file that
    /// ends in .woff or .woff2 is a font that NuxPdf does not read, and is listed there too. Files with any
    /// other ending are not looked at. Look at <see cref="SkippedFiles"/> after the call if every font of the
    /// folder must be there; <see cref="AddFile"/> throws instead.
    /// </para>
    /// <para>
    /// The files are taken in the order of their full paths, compared character by character, on every
    /// operating system. That decides which one stays when two files hold a font of the same names.
    /// </para>
    /// </remarks>
    /// <param name="path">The folder.</param>
    /// <param name="includeSubfolders">True to register the fonts in the folders inside it as well, however deep.</param>
    /// <returns>This collection, so that calls can follow one another.</returns>
    /// <exception cref="DirectoryNotFoundException">There is no such folder.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder, or with <paramref name="includeSubfolders"/> a folder inside it, may not be read.</exception>
    public PdfFontCollection AddFolder(string path, bool includeSubfolders = false)
    {
        ArgumentNullException.ThrowIfNull(path);
        string folder = Path.GetFullPath(path);
        if (!Directory.Exists(folder))
            throw new DirectoryNotFoundException(File.Exists(folder)
                ? $"'{folder}' is a file, not a folder. {nameof(AddFile)} registers one font file."
                : $"The font folder '{folder}' does not exist.");
        var files = Directory.EnumerateFiles(folder, "*", includeSubfolders ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
            .Where(HasFontEnding).Order(StringComparer.Ordinal).ToList();

        var registered = Volatile.Read(ref _table).Files;
        var found = new List<Candidate>(files.Count);
        foreach (string file in files)
            if (!registered.Contains(file)) found.Add(Candidate.Of(new FontSource.OfFile(file)));
        Register(found, skipWhatCannotBeUsed: true);
        return this;
    }

    /// <summary>
    /// Registers the fonts that are embedded in an assembly as resources: every resource whose name ends in
    /// .ttf, .otf, .ttc or .otc. The names of the fonts are read now, and the tables they are used through
    /// are checked; a font is loaded when it is first used.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A project embeds its fonts with <c>&lt;EmbeddedResource Include="fonts\*.ttf" /&gt;</c>. The name of a
    /// resource is then the default namespace of the project, the folder and the file name, with dots between
    /// them: <c>MyApp.fonts.NotoSans-Regular.ttf</c>. <paramref name="prefix"/> picks the resources of one
    /// folder: <c>"MyApp.fonts."</c>.
    /// </para>
    /// <para>
    /// As with <see cref="AddFolder"/>, a resource that is not a usable font does not stop the others: it is
    /// left out, and <see cref="SkippedFiles"/> names it and says why. The resources are taken in the order
    /// of their names, compared character by character.
    /// </para>
    /// </remarks>
    /// <param name="assembly">The assembly, such as <c>typeof(Program).Assembly</c>.</param>
    /// <param name="prefix">
    /// Null for every resource of the assembly, or what the names of the wanted resources start with. Upper
    /// and lower case are told apart.
    /// </param>
    /// <returns>This collection, so that calls can follow one another.</returns>
    /// <exception cref="ArgumentException">
    /// No resource of the assembly has a name that starts with <paramref name="prefix"/>; the message lists the
    /// names the assembly has. Or the assembly is a dynamic one, which has no resources.
    /// </exception>
    public PdfFontCollection AddResources(Assembly assembly, string? prefix = null)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        if (assembly.IsDynamic)
            throw new ArgumentException($"The assembly {assembly.GetName().Name} is a dynamic assembly, one that is made while the program runs. It has no embedded resources to register.", nameof(assembly));
        string[] all = assembly.GetManifestResourceNames();
        var wanted = all.Where(name => prefix is null || name.StartsWith(prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();
        if (prefix is not null && wanted.Count == 0)
        {
            const int mostListed = 20;
            string has = all.Length == 0 ? "The assembly has no embedded resources."
                : "Its resources are: " + string.Join(", ", all.Order(StringComparer.Ordinal).Take(mostListed)) + (all.Length > mostListed ? $", and {all.Length - mostListed} more." : ".");
            throw new ArgumentException($"No resource of the assembly {assembly.GetName().Name} has a name that starts with '{prefix}'. {has}", nameof(prefix));
        }

        var registered = Volatile.Read(ref _table).Resources;
        var found = new List<Candidate>();
        foreach (string name in wanted.Where(HasFontEnding))
            if (!registered.Contains((assembly, name))) found.Add(Candidate.Of(new FontSource.OfResource(assembly, name)));
        Register(found, skipWhatCannotBeUsed: true);
        return this;
    }

    /// <summary>
    /// Registers a font from the bytes of its file: TrueType, OpenType or a collection, of which every font is
    /// registered. The bytes are copied, so changing the array afterwards does not change the font, and the
    /// copy is kept for as long as the collection is.
    /// </summary>
    /// <param name="font">The bytes of the font file.</param>
    /// <param name="name">
    /// What to call these bytes in the message of an exception, such as the name of the file or the record they
    /// come from. It is not the name of the font, which is read from the font. Null for no name.
    /// </param>
    /// <returns>This collection, so that calls can follow one another.</returns>
    /// <exception cref="PdfNotSupportedException">The bytes are not a font that can be used. The message says why.</exception>
    /// <exception cref="InvalidOperationException">
    /// The bytes hold a font that has a name of one that is registered already, and the two are not the same
    /// font. The message names both, and nothing is registered.
    /// </exception>
    public PdfFontCollection AddBytes(byte[] font, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(font);
        return AddOwnedBytes((byte[])font.Clone(), name);
    }

    /// <summary>
    /// Registers a font from a stream that holds its file: TrueType, OpenType or a collection, of which every
    /// font is registered. The stream is read from where it stands to its end and is left open. What was read
    /// is kept for as long as the collection is.
    /// </summary>
    /// <param name="font">The stream.</param>
    /// <param name="name">
    /// What to call the stream in the message of an exception, such as the name of the file or the record it
    /// comes from. It is not the name of the font, which is read from the font. Null for no name.
    /// </param>
    /// <returns>This collection, so that calls can follow one another.</returns>
    /// <exception cref="PdfNotSupportedException">What the stream holds is not a font that can be used. The message says why.</exception>
    /// <exception cref="IOException">
    /// Reading the stream failed. The message names the stream by <paramref name="name"/>, and the stream's own
    /// exception is the <see cref="Exception.InnerException"/>.
    /// </exception>
    /// <exception cref="ArgumentException">The stream cannot be read from.</exception>
    /// <exception cref="InvalidOperationException">
    /// The stream holds a font that has a name of one that is registered already, and the two are not the same
    /// font. The message names both, and nothing is registered.
    /// </exception>
    public PdfFontCollection AddStream(Stream font, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(font);
        if (!font.CanRead) throw new ArgumentException($"{(name is null ? "The stream" : $"The stream '{name}'")} cannot be read from.", nameof(font));
        using var bytes = new MemoryStream();
        try { font.CopyTo(bytes); }
        catch (IOException e)
        {
            throw new IOException($"{(name is null ? "The stream of a font" : $"'{name}'")} could not be read: {e.Message}", e);
        }
        if (bytes.Length == 0 && font.CanSeek && font.Position > 0)
            throw new PdfNotSupportedException($"{(name is null ? "The stream" : $"The stream '{name}'")} holds nothing from where it stands, at or beyond its end. Set {nameof(Stream.Position)} to 0 before the call.");
        return AddOwnedBytes(bytes.ToArray(), name);
    }

    private PdfFontCollection AddOwnedBytes(byte[] font, string? name)
    {
        var source = new FontSource.InMemory(font, name);
        List<FontDescription> fonts;
        try { fonts = source.Describe(); }
        catch (PdfNotSupportedException e) { throw new PdfNotSupportedException($"{source.Is} not a font that can be used: {e.Message}", e); }
        Register([new Candidate(source, fonts, null)], skipWhatCannotBeUsed: false);
        return this;
    }

    private static bool HasFontEnding(string name) => FontFileEndings.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase);

    /// <summary>One file, resource or array that a call wants to register: its fonts, or why it cannot be used.</summary>
    private sealed record Candidate(FontSource Source, List<FontDescription>? Fonts, string? Reason)
    {
        /// <summary>Reads the names of the fonts. Nothing is thrown for a source that is not a usable font.</summary>
        public static Candidate Of(FontSource source)
        {
            try { return new Candidate(source, source.Describe(), null); }
            catch (Exception e) when (e is PdfNotSupportedException or NotSupportedException or IOException or UnauthorizedAccessException) { return new Candidate(source, null, e.Message); }
        }
    }

    /// <summary>
    /// Takes fonts into the collection. Everything slow, which is reading, has been done by the caller: this
    /// makes the next table from the one that is there and puts it in its place.
    /// </summary>
    /// <param name="candidates">The sources, in the order in which they are to be taken.</param>
    /// <param name="skipWhatCannotBeUsed">
    /// True for a folder or the resources of an assembly: a source that cannot be used is listed in
    /// <see cref="SkippedFiles"/>. False for a single source: it throws.
    /// </param>
    private void Register(IReadOnlyList<Candidate> candidates, bool skipWhatCannotBeUsed)
    {
        if (candidates.Count == 0) return;
        lock (_registering)
        {
            var table = _table;
            var groups = table.Groups.ToBuilder();
            var faces = table.Faces.ToBuilder();
            var files = table.Files.ToBuilder();
            var resources = table.Resources.ToBuilder();
            var skipped = table.Skipped;
            int order = table.Registered;

            foreach (var candidate in candidates)
            {
                var source = candidate.Source;
                string? reason = candidate.Reason;
                if (reason is null && Clash(candidate.Fonts!, faces) is var (clashing, shared, kept))
                {
                    const string keepsOne = "A collection keeps one font under a name: register only one of them, or put the other into a collection of its own.";
                    string named = $"the font \"{clashing.FullName}\"", thrown;
                    if (kept is null)
                    {
                        thrown = $"{source.Holds} two different fonts that are both named \"{shared}\". A collection keeps one font under a name.";
                        reason = $"It holds two different fonts that are both named \"{shared}\".";
                    }
                    else if (Names.Equals(kept.Font.FullName, clashing.FullName))
                    {
                        string registered = $"{named}, and a font of that name is registered already, from {kept.Source.From}. The two are not the same font";
                        thrown = $"{source.Holds} {registered}. {keepsOne}";
                        reason = $"It holds {registered}, and the one that was registered first stays.";
                    }
                    else
                    {
                        // The two are called differently, and one of the names by which a face is asked for is the same.
                        string registered = $"{named}. Its name \"{shared}\" is already a name of the font \"{kept.Font.FullName}\", which was registered from {kept.Source.From}";
                        thrown = $"{source.Holds} {registered}. {keepsOne}";
                        reason = $"It holds {registered}, and the one that was registered first stays.";
                    }
                    if (!skipWhatCannotBeUsed) throw new InvalidOperationException(thrown);
                }
                // What is said about a source is what was found the last time it was looked at.
                skipped = skipped.RemoveAll(entry => entry.Source.IsSameAs(source));
                if (reason is not null)
                {
                    skipped = skipped.Add((source, PdfSkippedFontFile.Of(source.Name, reason)));
                    continue;
                }

                source.Fonts = candidate.Fonts!.Count;
                if (source is FontSource.OfFile file) files.Add(file.Path);
                else if (source is FontSource.OfResource resource) resources.Add((resource.Assembly, resource.ResourceName));
                foreach (var font in candidate.Fonts)
                {
                    // The same font again, from this place or another: the first one stays. It is the same font,
                    // because a different one with one of these names would have been a clash.
                    if (font.FaceNames.Any(faces.ContainsKey)) continue;
                    var face = new RegisteredFace(source, font, order++);
                    foreach (string name in font.FaceNames) faces[name] = face;
                    Add(groups, font.Family, face, isFamily: true);
                    if (!font.IsOfTheFamilysFour) Add(groups, font.OrdinaryFamily, face, isFamily: false);
                }
            }
            // A call that found nothing new leaves the table as it is, with the lists that were made from it.
            if (order == table.Registered && files.Count == table.Files.Count && resources.Count == table.Resources.Count && ReferenceEquals(skipped, table.Skipped)) return;
            Volatile.Write(ref _table, new Table(groups.ToImmutable(), faces.ToImmutable(), files.ToImmutable(), resources.ToImmutable(), skipped, order));
        }
    }

    private static void Add(ImmutableDictionary<string, Group>.Builder groups, string name, RegisteredFace face, bool isFamily) =>
        groups[name] = groups.TryGetValue(name, out var group) ? group.With(face, isFamily) : new Group(name, [face], isFamily);

    /// <summary>
    /// The first font of a source that cannot be taken, because a name by which its face would be asked for (its
    /// full name, its PostScript name, or family and style together) is a name of a different font already:
    /// of one that is registered (<c>Kept</c>), or of one in the same source (<c>Kept</c> is null). With it, the
    /// name. Null when there is none. Two fonts are the same font when their fingerprints are.
    /// </summary>
    private static (FontDescription Font, string Name, RegisteredFace? Kept)? Clash(List<FontDescription> fonts, ImmutableDictionary<string, RegisteredFace>.Builder faces)
    {
        Dictionary<string, FontDescription>? own = null;
        foreach (var font in fonts)
            foreach (string name in font.FaceNames)
            {
                if (faces.TryGetValue(name, out var registered))
                {
                    if (registered.Font.Fingerprint != font.Fingerprint) return (font, name, registered);
                }
                else if (fonts.Count > 1)
                {
                    own ??= new Dictionary<string, FontDescription>(Names);
                    if (!own.TryAdd(name, font) && own[name].Fingerprint != font.Fingerprint) return (font, name, null);
                }
            }
        return null;
    }

    // ---- asking -----------------------------------------------------------------------------

    /// <summary>
    /// The family of the given name, with its regular, bold, italic and bold italic faces chosen as the
    /// remarks of <see cref="PdfFontCollection"/> say. Asking again gives the same family, with the same faces,
    /// until another font of that family is registered; the faces stay the same objects after that too.
    /// </summary>
    /// <remarks>
    /// Nothing is loaded by this call, and it waits for nothing. Each face is loaded from its file when it is
    /// first used, which for a document is while it is laid out. A file that has been removed since it was
    /// registered, or that holds something else now, makes that first use throw <see cref="IOException"/>,
    /// naming the font and the file.
    /// </remarks>
    /// <param name="name">
    /// A family name such as "Noto Sans" or "Arimo". Case and the spaces around it make no difference.
    /// </param>
    /// <exception cref="PdfFontNotFoundException">
    /// No font of that name is registered. The message lists the names that are, and names the closest one.
    /// </exception>
    public PdfFontFamily GetFamily(string name) => Named(name, nameof(name));

    private PdfFontFamily Named(string name, string parameter)
    {
        ArgumentNullException.ThrowIfNull(name, parameter);
        var table = Volatile.Read(ref _table);
        return Find(table, name) ?? throw NotFound(table, name);
    }

    /// <summary>The family of the given name, as <see cref="GetFamily"/> gives it, or false when no font of that name is registered.</summary>
    public bool TryGetFamily(string name, [NotNullWhen(true)] out PdfFontFamily? family)
    {
        ArgumentNullException.ThrowIfNull(name);
        family = Find(Volatile.Read(ref _table), name);
        return family is not null;
    }

    /// <summary>
    /// One face of a family, for drawing with <see cref="PdfGraphics"/>: <c>new PdfFont(fonts.GetFace("Noto Sans", bold: true), 12)</c>.
    /// When the family has no face of its own for the style, this is the closest one it has, as it is.
    /// <see cref="GetFont"/> imitates the missing style instead.
    /// </summary>
    /// <param name="family">A family name, as for <see cref="GetFamily"/>.</param>
    /// <param name="bold">True for the bold face.</param>
    /// <param name="italic">True for the italic face.</param>
    /// <exception cref="PdfFontNotFoundException">No font of that name is registered.</exception>
    /// <exception cref="IOException">The file of the font is gone, cut short or another font by the time the font is first used.</exception>
    /// <exception cref="PdfNotSupportedException">The file of the font is damaged by the time the font is first used.</exception>
    public PdfFontFace GetFace(string family, bool bold = false, bool italic = false) => Named(family, nameof(family)).Get(bold, italic);

    /// <summary>
    /// A font at a size, ready for <see cref="PdfGraphics.DrawString"/>. When the family has no bold or no
    /// italic face of its own, the font imitates it (<see cref="PdfFont.SyntheticBold"/>,
    /// <see cref="PdfFont.SyntheticItalic"/>), as text in a <see cref="Document"/> does.
    /// </summary>
    /// <param name="family">A family name, as for <see cref="GetFamily"/>.</param>
    /// <param name="size">The size in points, 0 or more.</param>
    /// <param name="bold">True for bold.</param>
    /// <param name="italic">True for italic.</param>
    /// <exception cref="ArgumentOutOfRangeException">The size is below 0, larger than 2,147,483,647 or not a number.</exception>
    /// <exception cref="PdfFontNotFoundException">No font of that name is registered.</exception>
    /// <exception cref="IOException">The file of the font is gone, cut short or another font by the time the font is first used.</exception>
    /// <exception cref="PdfNotSupportedException">The file of the font is damaged by the time the font is first used.</exception>
    public PdfFont GetFont(string family, double size, bool bold = false, bool italic = false)
    {
        var (face, imitateBold, imitateItalic) = Named(family, nameof(family)).Resolve(bold, italic);
        return new PdfFont(face, size) { SyntheticBold = imitateBold, SyntheticItalic = imitateItalic };
    }

    /// <summary>
    /// The names of the families in the collection, in alphabetical order: the ones that come with NuxPdf and
    /// the family of every registered font. The names of single faces and of the smaller families inside a
    /// large one, which <see cref="GetFamily"/> also takes, are not listed.
    /// </summary>
    public IReadOnlyList<string> FamilyNames => Volatile.Read(ref _table).FamilyNames;

    /// <summary>
    /// The font files and resources that <see cref="AddFolder"/> and <see cref="AddResources"/> found and
    /// left out, each with the reason, in the order they were found. Empty when every font was registered.
    /// </summary>
    public IReadOnlyList<PdfSkippedFontFile> SkippedFiles => Volatile.Read(ref _table).SkippedFiles;

    /// <summary>The family for a name, or null.</summary>
    private static PdfFontFamily? Find(Table table, string name)
    {
        string key = name.Trim();
        // What was registered comes before what is built in, so a registered font can take a built-in name.
        if (table.Groups.TryGetValue(key, out var group)) return group.Family;
        if (table.Faces.TryGetValue(key, out var face)) return face.Alone;
        if (BuiltInFamilies.TryGetValue(key, out int builtIn)) return BuiltIn[builtIn].Family();
        // "Arimo Bold" is the built-in face for as long as "Arimo" is the built-in family.
        if (BuiltInFaces.TryGetValue(key, out var one) && !table.Groups.ContainsKey(BuiltIn[one.Family].Name))
        {
            ref var made = ref BuiltInFaceFamilies[one.Family * 4 + (one.Bold ? 1 : 0) + (one.Italic ? 2 : 0)];
            if (Volatile.Read(ref made) is { } family) return family;
            var mine = BuiltIn[one.Family].Family().OfOneFace(one.Bold, one.Italic);
            return Interlocked.CompareExchange(ref made, mine, null) ?? mine;
        }
        return null;
    }

    private static Dictionary<string, (int Family, bool Bold, bool Italic)> NamesOfBuiltInFaces()
    {
        var names = new Dictionary<string, (int, bool, bool)>(Names);
        for (int family = 0; family < BuiltIn.Length; family++)
            foreach (var (bold, italic) in new[] { (false, false), (true, false), (false, true), (true, true) })
            {
                // The words the built-in fonts use, and the words of the standard fonts: Times-Roman, Helvetica-Oblique.
                string[] styles = (bold, italic) switch
                {
                    (false, false) => ["Regular", "Roman"],
                    (true, false) => ["Bold"],
                    (false, true) => ["Italic", "Oblique"],
                    _ => ["Bold Italic", "Bold Oblique"],
                };
                foreach (string style in styles)
                {
                    names[$"{BuiltIn[family].Name} {style}"] = (family, bold, italic);
                    names[$"{BuiltIn[family].Name}-{style.Replace(" ", "")}"] = (family, bold, italic);
                }
            }
        return names;
    }

    private static PdfFontFamily Make(string name, IReadOnlyList<RegisteredFace> faces)
    {
        var (regular, bold, italic, boldItalic) = Choose(faces);
        return new PdfFontFamily(regular, bold, italic, boldItalic) { Name = name };
    }

    /// <summary>
    /// Chooses the four faces of a family from all the faces it has. The rule is written out in the remarks of
    /// <see cref="PdfFontCollection"/> and in the guide; change them together.
    /// </summary>
    private static (RegisteredFace Regular, RegisteredFace? Bold, RegisteredFace? Italic, RegisteredFace? BoldItalic) Choose(IReadOnlyList<RegisteredFace> faces)
    {
        // One width for the whole family: the one nearest to normal (5), and the narrower of two that are equally
        // near. A width that has no upright face of an ordinary weight is passed over while another has one, so
        // that a single black face of normal width does not stand in for a family of condensed faces.
        var withOrdinaryFace = faces.Where(face => !face.Font.Italic && face.Font.Weight is >= 300 and <= 500).Select(face => face.Font.Width).ToList();
        int width = (withOrdinaryFace.Count > 0 ? withOrdinaryFace : faces.Select(face => face.Font.Width)).MinBy(w => (Math.Abs(w - 5), w));
        var upright = faces.Where(face => face.Font.Width == width && !face.Font.Italic).ToList();
        var slanted = faces.Where(face => face.Font.Width == width && face.Font.Italic).ToList();
        if (upright.Count == 0)
        {
            // A family of italic faces only: they are its regular and bold faces too, so that nothing is slanted twice.
            var only = Nearest(slanted, 400)!;
            var heavier = BoldFor(only, slanted, 700);
            return (only, heavier, only, heavier);
        }
        var regular = Nearest(upright, 400)!;
        var bold = BoldFor(regular, upright, 700);
        // The italic faces fall into the same two kinds: those heavy enough to go with bold, and the others.
        var italic = Nearest(slanted.Where(face => !IsBoldBeside(face, regular)), regular.Font.Weight);
        var boldItalic = italic is null
            ? Nearest(slanted.Where(face => IsBoldBeside(face, regular)), bold?.Font.Weight ?? 700)
            : BoldFor(italic, slanted.Where(face => IsBoldBeside(face, regular)), bold?.Font.Weight ?? 700);
        return (regular, bold, italic, boldItalic);
    }

    private static RegisteredFace? Nearest(IEnumerable<RegisteredFace> faces, int weight) => faces
        .OrderBy(face => Math.Abs(face.Font.Weight - weight)).ThenByDescending(face => face.Font.Weight)
        .ThenByDescending(face => face.Font.IsOfTheFamilysFour).ThenBy(face => face.Order).FirstOrDefault();

    /// <summary>Whether a face is bold when it stands beside the regular one: heavier than it, and semi-bold at least.</summary>
    private static bool IsBoldBeside(RegisteredFace face, RegisteredFace regular) =>
        face.Font.Weight > regular.Font.Weight && face.Font.Weight >= 600;

    /// <summary>
    /// The bold face that goes with a regular one. A regular face that is semi-bold or heavier itself, with
    /// nothing heavier beside it, is its own bold face, so that it is not thickened. So is one whose file has the
    /// bold weight too, unless another face is nearer.
    /// </summary>
    private static RegisteredFace? BoldFor(RegisteredFace regular, IEnumerable<RegisteredFace> faces, int weight)
    {
        var nearest = Nearest(faces.Where(face => IsBoldBeside(face, regular)), weight);
        if (regular.HasBold && (nearest is null || Math.Abs(regular.Font.Bold - weight) <= Math.Abs(nearest.Font.Weight - weight))) return regular;
        return nearest ?? (regular.Font.Weight >= 600 ? regular : null);
    }

    // ---- the name that is not there ------------------------------------------------------------

    /// <summary>The error for a name that is not in a table. It is made from that table alone, and nothing waits for it.</summary>
    private static PdfFontNotFoundException NotFound(Table table, string name)
    {
        var families = table.FamilyNames;
        string asked = name.Trim();
        string? closest = null;
        (string Name, int Letters)? near = null;
        var message = new StringBuilder();
        if (asked.Length == 0) message.Append("The name of the font family is empty.");
        // Arial, Times New Roman and Courier New are what a program that used installed fonts asks for most. They
        // are not here unless the application registered them, and a built-in font stands in for each. That is
        // said; the built-in font is not given in its place.
        else if (WellKnown(table, asked) is var (installed, builtIn, isTheFamily))
        {
            closest = builtIn;
            message.Append(isTheFamily
                ? $"The font family \"{asked}\" is not in this font collection. \"{builtIn}\", which comes with NuxPdf, has the same character widths as {installed}."
                : $"The font \"{asked}\" is not in this font collection: {installed} is not registered. \"{builtIn}\", which comes with NuxPdf, has the same character widths as {installed}.");
        }
        // One letter wrong is a slip of the hand, whatever else the name looks like.
        else if ((near = Near(table, asked)) is var (slip, letters) && letters <= 1)
        {
            closest = slip;
            message.Append($"The font family \"{asked}\" is not in this font collection. Did you mean \"{closest}\"?");
        }
        else if (FamilyWithoutThatFace(table, asked) is var (family, face, has))
        {
            // A family and a style, and the family is there: what is missing is that one face.
            closest = family;
            message.Append($"The font \"{asked}\" is not in this font collection. The family \"{family}\" is, but it has no face called \"{face}\": its faces are {has}.");
            if (Simplified(face) is "BOLD" or "ITALIC" or "OBLIQUE" or "BOLDITALIC" or "BOLDOBLIQUE")
                message.Append($" For text in that style, ask for \"{family}\" and make the text bold or italic: a style without a face of its own is imitated.");
        }
        else
        {
            closest = near?.Name ?? ByItsStart(table, asked);
            message.Append($"The font family \"{asked}\" is not in this font collection.");
            if (closest is not null) message.Append($" Did you mean \"{closest}\"?");
        }

        const int mostListed = 40;
        message.Append("\nRegistered families: ").AppendJoin(", ", families.Take(mostListed));
        message.Append(families.Count > mostListed ? $", and {families.Count - mostListed} more ({nameof(PdfFontCollection)}.{nameof(FamilyNames)} has them all)." : ".");

        var skipped = table.SkippedFiles;
        if (skipped.Count > 0)
        {
            const int mostSkippedShown = 3;
            message.Append(skipped.Count == 1 ? "\nOne font file was left out when it was registered: " : $"\n{skipped.Count} font files were left out when they were registered, among them: ");
            message.AppendJoin("; ", skipped.Take(mostSkippedShown).Select(entry => $"'{entry.Source}' ({entry.Reason})"));
            message.Append(skipped.Count > mostSkippedShown ? $". {nameof(PdfFontCollection)}.{nameof(SkippedFiles)} has them all." : ".");
        }
        message.Append($"\nRegister the font's .ttf, .otf or .ttc file with {nameof(AddFile)}, {nameof(AddFolder)}, {nameof(AddResources)}, {nameof(AddBytes)} or {nameof(AddStream)} before asking for it. " +
            "NuxPdf does not look for the fonts that are installed on the computer.");
        return new PdfFontNotFoundException(message.ToString(), name, families, closest);
    }

    /// <summary>
    /// For the name of a font that most computers have and that is not registered here, alone or with one of
    /// its four styles ("Arial", "Courier New Bold", "TimesNewRomanPS-BoldItalicMT"): the font, the built-in
    /// family with the same character widths, and whether the name is the family alone. Null for other names.
    /// </summary>
    private static (string Installed, string BuiltIn, bool IsTheFamily)? WellKnown(Table table, string asked)
    {
        string wanted = Simplified(asked);
        foreach (var (installed, starts, builtIn) in SameWidths)
            foreach (string start in starts)
            {
                if (!wanted.StartsWith(start, StringComparison.Ordinal) || table.Groups.ContainsKey(installed)) continue;
                var rest = wanted.AsSpan(start.Length);
                if (rest.EndsWith("MT", StringComparison.Ordinal)) rest = rest[..^2];   // as PostScript names end
                foreach (string style in TheFourStyles)
                    if (rest.SequenceEqual(style)) return (installed, builtIn, Names.Equals(asked, installed));
            }
        return null;
    }

    /// <summary>Whether a text without spaces, in upper case, is one or more of the <see cref="StyleWords"/> and nothing else.</summary>
    private static bool IsMadeOfStyleWords(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty) return false;
        while (!text.IsEmpty)
        {
            int length = 0;
            foreach (string word in StyleWords)
                if (text.StartsWith(word, StringComparison.Ordinal)) length = word.Length;
            if (length == 0) return false;
            text = text[length..];
        }
        return true;
    }

    /// <summary>
    /// For a name that is a family of the table followed by the name of a style, such as "Noto Sans Mono Bold":
    /// the family, the style, and the faces the family has. The longest family name that fits is the one. Null
    /// when the name does not start with a family, and when what follows is not a style: "Helvetica Neue" is
    /// not a face that Helvetica lacks.
    /// </summary>
    private static (string Family, string Face, string Has)? FamilyWithoutThatFace(Table table, string asked)
    {
        string wanted = Simplified(asked);
        KnownName? best = null;
        string face = "";
        foreach (var known in table.KnownNames)
        {
            if (known.Kind == KnownName.OneFace || known.Simplified.Length >= wanted.Length || known.Simplified.Length == 0) continue;
            if (best is not null && (known.Simplified.Length < best.Simplified.Length || (known.Simplified.Length == best.Simplified.Length && known.Kind >= best.Kind))) continue;
            if (!wanted.StartsWith(known.Simplified, StringComparison.Ordinal)) continue;
            // The family has to end where a word of the name ends: "Noto Sans" is not the family of "Noto Sansation".
            int at = 0;
            for (int letters = 0; letters < known.Simplified.Length; at++)
                if (!IsSeparator(asked[at])) letters++;
            if (!IsSeparator(asked[at])) continue;
            if (!IsMadeOfStyleWords(wanted.AsSpan(known.Simplified.Length))) continue;
            (best, face) = (known, asked[at..].Trim(' ', '\t', '-', '_'));
        }
        if (best is null) return null;
        if (!table.Groups.TryGetValue(best.Name, out var group)) return (best.Name, face, BuiltInStyles);
        // What each face is called within this family: its style there, which for a smaller family is the ordinary one.
        var styles = group.Faces.Select(member => Names.Equals(member.Font.Family, group.Name) ? member.Font.Style : member.Font.OrdinaryStyle)
            .Distinct(Names).ToList();
        const int mostListed = 24;
        return (group.Name, face, string.Join(", ", styles.Take(mostListed)) + (styles.Count > mostListed ? $", and {styles.Count - mostListed} more" : ""));
    }

    /// <summary>
    /// The name that differs from the given one in spaces, hyphens and case only, or in a few letters, and in
    /// how many letters; null when no name is that close. Of two that are equally close, a family comes before
    /// a single face, and then the one that is first in the alphabet.
    /// </summary>
    private static (string Name, int Letters)? Near(Table table, string name)
    {
        string wanted = Simplified(name);
        if (wanted.Length == 0) return null;
        int limit = wanted.Length <= 4 ? 1 : wanted.Length <= 8 ? 2 : 3;
        KnownName? best = null;
        int bestDistance = limit;
        Span<int> rows = stackalloc int[2 * (MostLettersCompared + 1)];
        foreach (var known in table.KnownNames)
        {
            int distance = Distance(wanted, known.Simplified, bestDistance + 1, rows);
            if (distance > bestDistance || (best is not null && distance == bestDistance && !known.IsBefore(best))) continue;
            (best, bestDistance) = (known, distance);
        }
        return best is null ? null : (best.Name, bestDistance);
    }

    /// <summary>
    /// For a name that is the start of family names, the shortest of those families; otherwise, for a name that
    /// starts with family names, the longest of them. Null when neither is so, and for a name of one or two letters.
    /// </summary>
    private static string? ByItsStart(Table table, string name)
    {
        string wanted = Simplified(name);
        if (wanted.Length < 3) return null;
        KnownName? best = null;
        foreach (var known in table.KnownNames)
            if (known.Kind == KnownName.Family && known.Simplified.StartsWith(wanted, StringComparison.Ordinal)
                && (best is null || known.Simplified.Length < best.Simplified.Length || (known.Simplified.Length == best.Simplified.Length && known.IsBefore(best)))) best = known;
        if (best is not null) return best.Name;
        foreach (var known in table.KnownNames)
            if (known.Kind == KnownName.Family && known.Simplified.Length >= 3 && wanted.StartsWith(known.Simplified, StringComparison.Ordinal)
                && (best is null || known.Simplified.Length > best.Simplified.Length || (known.Simplified.Length == best.Simplified.Length && known.IsBefore(best)))) best = known;
        return best?.Name;
    }

    private static bool IsSeparator(char c) => char.IsWhiteSpace(c) || c is '-' or '_';

    /// <summary>A name without its spaces, hyphens and underscores, in upper case: what is left when the ways of writing a name are taken away.</summary>
    private static string Simplified(string name)
    {
        Span<char> letters = name.Length <= 128 ? stackalloc char[name.Length] : new char[name.Length];
        int count = 0;
        foreach (char c in name)
            if (!IsSeparator(c)) letters[count++] = char.ToUpperInvariant(c);
        return new string(letters[..count]);
    }

    /// <summary>Names longer than this are compared by their first letters only. No font name is that long.</summary>
    private const int MostLettersCompared = 96;

    /// <summary>
    /// How many letters have to be put in, taken out or exchanged to make one text of the other. A result of
    /// <paramref name="enough"/> or more only says that the two are at least that far apart.
    /// <paramref name="rows"/> is room to work in: twice <see cref="MostLettersCompared"/> plus one numbers.
    /// </summary>
    private static int Distance(ReadOnlySpan<char> a, ReadOnlySpan<char> b, int enough, Span<int> rows)
    {
        if (Math.Abs(a.Length - b.Length) >= enough) return enough;
        if (a.Length > MostLettersCompared) a = a[..MostLettersCompared];
        if (b.Length > MostLettersCompared) b = b[..MostLettersCompared];
        var previous = rows[..(b.Length + 1)];
        var current = rows.Slice(MostLettersCompared + 1, b.Length + 1);
        for (int j = 0; j <= b.Length; j++) previous[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            int least = i;
            for (int j = 1; j <= b.Length; j++)
            {
                current[j] = Math.Min(Math.Min(previous[j] + 1, current[j - 1] + 1), previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                least = Math.Min(least, current[j]);
            }
            if (least >= enough) return enough;   // it cannot get nearer from here
            var swap = previous;
            previous = current;
            current = swap;
        }
        return Math.Min(previous[b.Length], enough);
    }

    // ---- what the collection holds -------------------------------------------------------------

    /// <summary>
    /// Everything a collection holds at one moment. It never changes: registering makes the next one. So a
    /// thread that asks for a font, or that is told a name is not there, reads one table from start to end
    /// while others register and ask.
    /// </summary>
    private sealed class Table(
        ImmutableDictionary<string, Group> groups, ImmutableDictionary<string, RegisteredFace> faces, ImmutableHashSet<string> files, ImmutableHashSet<(Assembly, string)> resources, ImmutableList<(FontSource Source, PdfSkippedFontFile Entry)> skipped, int registered)
    {
        public static readonly Table Empty = new(
            ImmutableDictionary.Create<string, Group>(Names), ImmutableDictionary.Create<string, RegisteredFace>(Names), ImmutableHashSet.Create<string>(Paths),
            ImmutableHashSet<(Assembly, string)>.Empty, ImmutableList<(FontSource, PdfSkippedFontFile)>.Empty, 0);

        private IReadOnlyList<string>? _familyNames;
        private IReadOnlyList<PdfSkippedFontFile>? _skippedFiles;
        private KnownName[]? _knownNames;

        /// <summary>The faces under each name that a font gives a family, the typographic and the ordinary one.</summary>
        public ImmutableDictionary<string, Group> Groups => groups;
        /// <summary>
        /// The face under each name that a font gives one face: full name, PostScript name, family and style.
        /// One font under a name: a different font that has one of these names is not taken.
        /// </summary>
        public ImmutableDictionary<string, RegisteredFace> Faces => faces;
        /// <summary>The full paths of the files that are registered, so that none is read twice.</summary>
        public ImmutableHashSet<string> Files => files;
        public ImmutableHashSet<(Assembly, string)> Resources => resources;
        public ImmutableList<(FontSource Source, PdfSkippedFontFile Entry)> Skipped => skipped;
        /// <summary>How many fonts were registered: the place in the order of registration that the next one gets.</summary>
        public int Registered => registered;

        // The lists below are made when they are first asked for. Two threads may each make one; they are equal.
        public IReadOnlyList<string> FamilyNames => _familyNames ??= Array.AsReadOnly(
            groups.Values.Where(group => group.IsFamily).Select(group => group.Name).Concat(BuiltIn.Select(builtIn => builtIn.Name)).Distinct(Names).Order(Names).ToArray());

        public IReadOnlyList<PdfSkippedFontFile> SkippedFiles => _skippedFiles ??= Array.AsReadOnly(skipped.Select(entry => entry.Entry).ToArray());

        /// <summary>Every name that can be asked for, to find the one that was meant when a name is not there.</summary>
        public KnownName[] KnownNames => _knownNames ??= MakeKnownNames();

        private KnownName[] MakeKnownNames()
        {
            var known = new List<KnownName>(groups.Count + faces.Count + BuiltIn.Length + BuiltInFaces.Count);
            foreach (string family in FamilyNames) known.Add(new KnownName(family, Simplified(family), KnownName.Family));
            foreach (var group in groups.Values)
                if (!group.IsFamily) known.Add(new KnownName(group.Name, Simplified(group.Name), KnownName.SmallerFamily));
            foreach (string face in faces.Keys) known.Add(new KnownName(face, Simplified(face), KnownName.OneFace));
            foreach (var (face, of) in BuiltInFaces)
                if (!groups.ContainsKey(BuiltIn[of.Family].Name) && !faces.ContainsKey(face)) known.Add(new KnownName(face, Simplified(face), KnownName.OneFace));
            return known.ToArray();
        }
    }

    /// <summary>A name that can be asked for, with what it is the name of.</summary>
    private sealed record KnownName(string Name, string Simplified, int Kind)
    {
        public const int Family = 0, SmallerFamily = 1, OneFace = 2;

        /// <summary>Whether this name is the one to name of two that are equally close: a family first, then by the alphabet.</summary>
        public bool IsBefore(KnownName other) => Kind != other.Kind ? Kind < other.Kind : string.CompareOrdinal(Name, other.Name) < 0;
    }

    /// <summary>The faces that fonts list under one family name. It does not change: a family that gets a face is a new group.</summary>
    private sealed class Group(string name, ImmutableArray<RegisteredFace> faces, bool isFamily)
    {
        private PdfFontFamily? _family;

        /// <summary>The name as the font that was registered first spells it.</summary>
        public string Name => name;
        public ImmutableArray<RegisteredFace> Faces => faces;
        /// <summary>True when a font names this as the family it belongs to; false for a smaller family inside one.</summary>
        public bool IsFamily => isFamily;

        public Group With(RegisteredFace face, bool namesItAsItsFamily) => new(name, faces.Add(face), isFamily || namesItAsItsFamily);

        /// <summary>The family of these faces: one object, made when it is first asked for.</summary>
        public PdfFontFamily Family
        {
            get
            {
                if (Volatile.Read(ref _family) is { } made) return made;
                var mine = Make(name, faces);
                return Interlocked.CompareExchange(ref _family, mine, null) ?? mine;
            }
        }
    }

    /// <summary>Where the bytes of registered fonts are: in a file, in a resource of an assembly, or in memory.</summary>
    private abstract class FontSource
    {
        private readonly object _reading = new();
        private byte[]? _bytes;

        /// <summary>How many fonts the source holds. The fonts of a collection file share one copy of its bytes.</summary>
        public int Fonts { get; set; } = 1;

        /// <summary>What <see cref="PdfSkippedFontFile.Source"/> says: the full path, the name of the resource, or the name that was given.</summary>
        public abstract string Name { get; }
        /// <summary>The source as the start of a sentence that goes on with a noun: "The file 'x' is".</summary>
        public abstract string Is { get; }
        /// <summary>The source as the start of a sentence that says what is in it: "The file 'x' holds".</summary>
        public abstract string Holds { get; }
        /// <summary>The source inside a sentence: "the file 'x'".</summary>
        public abstract string From { get; }
        /// <summary>Whether what is there when a font is loaded may be something else than what was registered.</summary>
        public virtual bool MayChange => false;

        public abstract bool IsSameAs(FontSource other);
        /// <summary>Reads the names of the fonts, and no more of the source than they need.</summary>
        public abstract List<FontDescription> Describe();
        protected abstract byte[] Read();

        /// <summary>All the bytes, for loading a font.</summary>
        public byte[] Bytes()
        {
            if (Volatile.Read(ref _bytes) is { } kept) return kept;
            lock (_reading)
            {
                if (_bytes is { } readMeanwhile) return readMeanwhile;
                byte[] read = Read();
                if (Fonts > 1) Volatile.Write(ref _bytes, read);
                return read;
            }
        }

        /// <summary>A file. It is read when a font of it is loaded.</summary>
        public sealed class OfFile(string path) : FontSource
        {
            /// <summary>The full path.</summary>
            public string Path => path;
            public override string Name => path;
            public override string Is => $"The file '{path}' is";
            public override string Holds => $"The file '{path}' holds";
            public override string From => $"the file '{path}'";
            public override bool MayChange => true;
            public override bool IsSameAs(FontSource other) => other is OfFile file && Paths.Equals(file.Path, path);

            public override List<FontDescription> Describe()
            {
                using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                return FontFileReader.Describe(new FontBytes.OnDisk(handle));
            }

            protected override byte[] Read() => File.ReadAllBytes(path);
        }

        /// <summary>A resource of an assembly. It is read when a font of it is loaded.</summary>
        public sealed class OfResource(Assembly assembly, string name) : FontSource
        {
            public Assembly Assembly => assembly;
            public string ResourceName => name;
            public override string Name => name;
            public override string Is => $"The resource '{name}' of the assembly {assembly.GetName().Name} is";
            public override string Holds => $"The resource '{name}' of the assembly {assembly.GetName().Name} holds";
            public override string From => $"the resource '{name}' of the assembly {assembly.GetName().Name}";
            public override bool IsSameAs(FontSource other) => other is OfResource resource && resource.Assembly == assembly && resource.ResourceName == name;

            private Stream Open() => assembly.GetManifestResourceStream(name)
                ?? throw new IOException($"The resource '{name}' of the assembly {assembly.GetName().Name} could not be opened.");

            public override List<FontDescription> Describe()
            {
                using var stream = Open();
                return FontFileReader.Describe(stream.CanSeek ? new FontBytes.OnStream(stream) : new FontBytes.InMemory(ReadAll(stream)));
            }

            protected override byte[] Read()
            {
                using var stream = Open();
                return ReadAll(stream);
            }

            private static byte[] ReadAll(Stream stream)
            {
                if (stream.CanSeek)
                {
                    byte[] bytes = new byte[stream.Length - stream.Position];
                    stream.ReadExactly(bytes);
                    return bytes;
                }
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                return copy.ToArray();
            }
        }

        /// <summary>Bytes that nothing else holds, with the name the caller gave them, if any.</summary>
        public sealed class InMemory(byte[] owned, string? name) : FontSource
        {
            public override string Name => name ?? $"{owned.Length} bytes";
            public override string Is => name is null ? $"The {owned.Length} bytes are" : $"'{name}' is";
            public override string Holds => name is null ? $"The {owned.Length} bytes hold" : $"'{name}' holds";
            public override string From => name is null ? "bytes that were given no name" : $"'{name}'";
            public override bool IsSameAs(FontSource other) => ReferenceEquals(this, other);
            public override List<FontDescription> Describe() => FontFileReader.Describe(new FontBytes.InMemory(owned));
            protected override byte[] Read() => owned;
        }
    }

    /// <summary>One registered font. It is loaded the first time its face is asked for, and once.</summary>
    private sealed class RegisteredFace(FontSource source, FontDescription font, int order) : FaceSource
    {
        private readonly object _loading = new();
        private PdfFontFace? _face;
        private PdfFontFamily? _alone;

        public override bool HasBold => font.Bold > 0;
        public FontDescription Font => font;
        public FontSource Source => source;
        /// <summary>The place in the order of registration.</summary>
        public int Order => order;

        /// <summary>The family of this one face, for when it is asked for by a name of its own: one object.</summary>
        public PdfFontFamily Alone
        {
            get
            {
                if (Volatile.Read(ref _alone) is { } made) return made;
                var mine = Make(font.OrdinaryFamily, [this]);
                return Interlocked.CompareExchange(ref _alone, mine, null) ?? mine;
            }
        }

        public override PdfFontFace Face
        {
            get
            {
                if (Volatile.Read(ref _face) is { } loaded) return loaded;
                // Threads that ask together wait here for the one that loads, and all get its face. A failure
                // is not remembered: the next call tries again.
                lock (_loading)
                {
                    if (_face is null) Volatile.Write(ref _face, Load());
                    return _face!;
                }
            }
        }

        private PdfFontFace Load()
        {
            string from = source.From;
            byte[] bytes;
            try { bytes = source.Bytes(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new IOException($"The font \"{font.FullName}\" could not be loaded: {from} could be read when the font was registered, but not now, when it is first used. {e.Message}", e);
            }
            if (source.MayChange)
            {
                // A file can have been replaced since its names were read. What is loaded has to be the font that
                // was registered, not whatever is at that path now.
                const string keep = "Font files have to stay as they are while the collection is in use.";
                List<FontDescription> now;
                // The names only: loading the font, next, checks its tables.
                try { now = FontFileReader.Describe(new FontBytes.InMemory(bytes), checkTables: false); }
                catch (PdfNotSupportedException e)
                {
                    throw new IOException($"The font \"{font.FullName}\" could not be loaded: {from} has changed since the font was registered, and is not a font that can be used now ({e.Message}) {keep}", e);
                }
                // The same font has the same fingerprint. One of the same names with another is another font too:
                // another version of it, or other glyphs under its names.
                var there = now.FirstOrDefault(found => found.Index == font.Index);
                if (there is null || there.Fingerprint != font.Fingerprint)
                {
                    string holds = there is not null && Names.Equals(there.FullName, font.FullName) ? $"a different font that is named \"{there.FullName}\""
                        : now.Count == 1 ? $"the font \"{now[0].FullName}\"" : $"{now.Count} fonts, the first of them \"{now[0].FullName}\"";
                    throw new IOException($"The font \"{font.FullName}\" could not be loaded: {from} has changed since the font was registered, and holds {holds} now. {keep}");
                }
            }
            try { return PdfFontFace.FromOwnedBytes(bytes, font.Index); }
            catch (Exception e) when (e is PdfNotSupportedException or ArgumentOutOfRangeException)
            {
                throw new PdfNotSupportedException($"The font \"{font.FullName}\" could not be loaded from {from}: {e.Message}", e);
            }
        }
    }
}

/// <summary>
/// A font file or resource that <see cref="PdfFontCollection.AddFolder"/> or <see cref="PdfFontCollection.AddResources"/>
/// found and left out: see <see cref="PdfFontCollection.SkippedFiles"/>. Two are equal when they have the same source and reason.
/// </summary>
public sealed class PdfSkippedFontFile : IEquatable<PdfSkippedFontFile>
{
    // Not a record: that would fix the values it has for good, as its constructor and Deconstruct are public.
    internal static PdfSkippedFontFile Of(string source, string reason) => new((source, reason));
    private PdfSkippedFontFile((string Source, string Reason) values) => (Source, Reason) = values;

    /// <summary>Makes one, which a program has no use for. Version 1.0.0 no longer has this.</summary>
    /// <param name="Source">The full path of the file, or the name of the resource.</param>
    /// <param name="Reason">Why it was left out, as a sentence.</param>
    [Obsolete("Only a PdfFontCollection makes these. Version 1.0.0 no longer has this constructor.")]
    public PdfSkippedFontFile(string Source, string Reason) : this((Source, Reason)) { }

    /// <summary>The full path of the file, or the name of the resource.</summary>
    public string Source { get; }
    /// <summary>Why it was left out, as a sentence.</summary>
    public string Reason { get; }

    /// <summary>Takes it apart. Version 1.0.0 no longer has this: read <see cref="Source"/> and <see cref="Reason"/>.</summary>
    /// <param name="Source">The value of <see cref="Source"/>.</param>
    /// <param name="Reason">The value of <see cref="Reason"/>.</param>
    [Obsolete("Read Source and Reason instead: version 1.0.0 no longer takes this apart.")]
    public void Deconstruct(out string Source, out string Reason) => (Source, Reason) = (this.Source, this.Reason);

    /// <summary>Whether the other one has the same <see cref="Source"/> and <see cref="Reason"/>.</summary>
    public bool Equals(PdfSkippedFontFile? other) => other is not null && Source == other.Source && Reason == other.Reason;
    /// <summary>Whether the other object is a <see cref="PdfSkippedFontFile"/> that is equal to this one.</summary>
    public override bool Equals(object? obj) => Equals(obj as PdfSkippedFontFile);
    /// <summary>A hash code made from the source and the reason.</summary>
    public override int GetHashCode() => HashCode.Combine(Source, Reason);
    /// <summary>Whether the two are equal, or both null.</summary>
    public static bool operator ==(PdfSkippedFontFile? left, PdfSkippedFontFile? right) => left is null ? right is null : left.Equals(right);
    /// <summary>Whether the two differ.</summary>
    public static bool operator !=(PdfSkippedFontFile? left, PdfSkippedFontFile? right) => !(left == right);
    /// <summary>The source and the reason, for a log.</summary>
    public override string ToString() => $"{nameof(PdfSkippedFontFile)} {{ {nameof(Source)} = {Source}, {nameof(Reason)} = {Reason} }}";
}

/// <summary>
/// Thrown when a <see cref="PdfFontCollection"/> is asked for a font family it does not have. The message says
/// which name was asked for, lists the names that are registered, and names the closest one when one is close.
/// </summary>
public sealed class PdfFontNotFoundException : PdfException
{
    internal PdfFontNotFoundException(string message, string familyName, IReadOnlyList<string> registeredFamilies, string? closestName) : base(message)
    {
        FamilyName = familyName;
        RegisteredFamilies = registeredFamilies;
        ClosestName = closestName;
    }

    /// <summary>The name that was asked for.</summary>
    public string FamilyName { get; }
    /// <summary>The family names the collection had when it was asked: <see cref="PdfFontCollection.FamilyNames"/>.</summary>
    public IReadOnlyList<string> RegisteredFamilies { get; }
    /// <summary>
    /// The registered name that was most likely meant, or null when none is close. For a name that is a family
    /// and a style the family has no face for, this is the family.
    /// </summary>
    public string? ClosestName { get; }
}
