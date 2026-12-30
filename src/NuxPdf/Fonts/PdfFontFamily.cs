using NuxPdf.Layout;

namespace NuxPdf;

/// <summary>
/// The regular, bold, italic and bold-italic faces of a typeface.
/// </summary>
/// <remarks>
/// <see cref="Arimo"/>, <see cref="Tinos"/> and <see cref="Cousine"/> come with the library and are embedded in
/// the PDF, so text looks the same everywhere and is not limited to Western European characters.
/// <see cref="Helvetica"/>, <see cref="Times"/> and <see cref="Courier"/> are the standard PDF fonts: nothing is
/// embedded, the viewer draws them with whatever it has, and they cover Windows-1252 only.
/// A family of your own fonts comes from a <see cref="PdfFontCollection"/>, by its name.
/// </remarks>
public sealed class PdfFontFamily
{
    // Where each face comes from. A family from a PdfFontCollection loads a face from its file the first time
    // that face is asked for; every other family holds faces that are loaded already. Null: the family has
    // no face of its own for that style.
    private readonly FaceSource _regular;
    private readonly FaceSource? _bold, _italic, _boldItalic;

    /// <summary>The upright face of normal weight, which every family has.</summary>
    /// <exception cref="IOException">
    /// The family is from a <see cref="PdfFontCollection"/>, and the file of the face is gone, cut short or another font by
    /// the time the face is first used.
    /// </exception>
    /// <exception cref="PdfNotSupportedException">The same, and the file is damaged.</exception>
    public PdfFontFace Regular => _regular.Face;
    /// <summary>
    /// The bold face, or <see cref="Regular"/> when the family was given none. The text of a <see cref="Document"/>
    /// is then thickened to look bold; text drawn with this face yourself is not.
    /// </summary>
    /// <exception cref="IOException">
    /// The family is from a <see cref="PdfFontCollection"/>, and the file of the face is gone, cut short or another font by
    /// the time the face is first used.
    /// </exception>
    /// <exception cref="PdfNotSupportedException">The same, and the file is damaged.</exception>
    public PdfFontFace Bold => (_bold ?? _regular).Face;
    /// <summary>
    /// The italic face, or <see cref="Regular"/> when the family was given none. The text of a <see cref="Document"/>
    /// is then slanted to look italic; text drawn with this face yourself is not.
    /// </summary>
    /// <exception cref="IOException">
    /// The family is from a <see cref="PdfFontCollection"/>, and the file of the face is gone, cut short or another font by
    /// the time the face is first used.
    /// </exception>
    /// <exception cref="PdfNotSupportedException">The same, and the file is damaged.</exception>
    public PdfFontFace Italic => (_italic ?? _regular).Face;
    /// <summary>
    /// The bold italic face, or else the first of <see cref="Bold"/>, <see cref="Italic"/> and <see cref="Regular"/>
    /// that the family was given. The text of a <see cref="Document"/> is then thickened or slanted for what is
    /// missing.
    /// </summary>
    /// <exception cref="IOException">
    /// The family is from a <see cref="PdfFontCollection"/>, and the file of the face is gone, cut short or another font by
    /// the time the face is first used.
    /// </exception>
    /// <exception cref="PdfNotSupportedException">The same, and the file is damaged.</exception>
    public PdfFontFace BoldItalic => (_boldItalic ?? _bold ?? _italic ?? _regular).Face;

    /// <summary>
    /// Missing variants fall back to the closest face that was supplied. The file of a face can have the bold one too, as a font with all weights
    /// in one file has: that is the bold face, or the bold italic one, where none is given.
    /// </summary>
    public PdfFontFamily(PdfFontFace regular, PdfFontFace? bold = null, PdfFontFace? italic = null, PdfFontFace? boldItalic = null)
        : this(new FaceSource.Given(regular ?? throw new ArgumentNullException(nameof(regular))), Given(bold), Given(italic), Given(boldItalic)) { }

    /// <summary>A family whose faces may not be loaded yet.</summary>
    /// <param name="regular">The regular face.</param>
    /// <param name="bold">The bold face, or null for the one in the file of the regular one, where that has it.</param>
    /// <param name="italic">The italic face, or null.</param>
    /// <param name="boldItalic">The bold italic face, or null for the one in the file of the italic one, where that has it.</param>
    /// <param name="asGiven">Whether the family has these faces and no others: what the files have besides is not looked for.</param>
    internal PdfFontFamily(FaceSource regular, FaceSource? bold, FaceSource? italic, FaceSource? boldItalic, bool asGiven = false)
    {
        (_regular, _bold, _italic, _boldItalic) = (regular, bold, italic, boldItalic);
        if (asGiven) return;
        // A file with all weights is its own bold face, also where a program gives it twice.
        _bold = bold is null ? regular.Bold : bold.Bold ?? bold;
        _boldItalic = boldItalic is null ? italic?.Bold : boldItalic.Bold ?? boldItalic;
    }

    private static FaceSource? Given(PdfFontFace? face) => face is null ? null : new FaceSource.Given(face);

    /// <summary>
    /// Loads a family from its font files, which are embedded in the PDF: of a font with TrueType outlines only the
    /// characters that are used, a font with CFF outlines (most .otf files) whole. Load the family once and share it
    /// between documents. A style without a file is imitated from the others. Of a font with all weights in one file (a variable font), that
    /// one file is enough: normal text gets its regular weight and bold text its own bold.
    /// </summary>
    /// <param name="regular">The font file of the regular face: .ttf, .otf, or .ttc, of which the first font is
    /// taken.</param>
    /// <param name="bold">The file of the bold face, or null.</param>
    /// <param name="italic">The file of the italic face, or null.</param>
    /// <param name="boldItalic">The file of the bold italic face, or null.</param>
    /// <exception cref="FileNotFoundException">One of the files does not exist.</exception>
    /// <exception cref="DirectoryNotFoundException">The folder of one of the files does not exist.</exception>
    /// <exception cref="PdfNotSupportedException">
    /// A file is not a font that can be used, or it is damaged. The message says what was found.
    /// </exception>
    /// <example>
    /// <code>
    /// // using NuxPdf; using NuxPdf.Layout;
    /// var family = PdfFontFamily.FromFiles("fonts/DejaVuSans.ttf", bold: "fonts/DejaVuSans-Bold.ttf");
    /// var doc = new Document { Font = family };
    /// doc.AddSection().AddParagraph("Regular and ").AddBold("bold");
    /// doc.Save("own-font.pdf");
    /// </code>
    /// </example>
    public static PdfFontFamily FromFiles(string regular, string? bold = null, string? italic = null, string? boldItalic = null) => new(
        FromFile(regular, nameof(regular)),
        bold is null ? null : FromFile(bold, nameof(bold)),
        italic is null ? null : FromFile(italic, nameof(italic)),
        boldItalic is null ? null : FromFile(boldItalic, nameof(boldItalic)));

    private static PdfFontFace FromFile(string path, string parameter)
    {
        // What the system says of these names the path, whichever of the four files it is.
        ArgumentException.ThrowIfNullOrEmpty(path, parameter);
        if (path.Contains('\0')) throw new ArgumentException("The path of a font file has a character in it that no path can have (NUL).", parameter);
        return PdfFontFace.FromFile(path);
    }

    /// <summary>Family name written to RTF output; defaults to the regular face's family.</summary>
    /// <remarks>Given when the family is made, <c>new PdfFontFamily(face) { Name = "..." }</c>. A family does not change afterwards.</remarks>
    public string Name { get => _name ?? Regular.FamilyName; init => _name = value; }
    private string? _name;

    /// <summary>
    /// A font with the same character widths that most computers have, named in RTF output as the one to use
    /// when this family is not installed. Null when there is none.
    /// </summary>
    internal string? RtfSubstitute { get; private init; }

    /// <summary>
    /// The face for a style: <see cref="Regular"/>, <see cref="Bold"/>, <see cref="Italic"/> or
    /// <see cref="BoldItalic"/>, with what each of them gives when the family has no such face.
    /// </summary>
    /// <exception cref="IOException">
    /// The family is from a <see cref="PdfFontCollection"/>, and the file of the face is gone, cut short or another font by
    /// the time the face is first used.
    /// </exception>
    /// <exception cref="PdfNotSupportedException">The same, and the file is damaged.</exception>
    public PdfFontFace Get(bool bold, bool italic) => bold ? (italic ? BoldItalic : Bold) : (italic ? Italic : Regular);

    /// <summary>
    /// A family of one face of this family, the one for the style: "Arimo Bold" as a family. The face is its
    /// regular face, and its bold or italic face too where it is bold or italic, so that it is not thickened
    /// or slanted a second time.
    /// </summary>
    internal PdfFontFamily OfOneFace(bool bold, bool italic)
    {
        var face = bold
            ? (italic ? _boldItalic ?? _bold ?? _italic ?? _regular : _bold ?? _regular)
            : (italic ? _italic ?? _regular : _regular);
        return new PdfFontFamily(face, bold ? face : null, italic ? face : null, bold && italic ? face : null) { _name = _name, RtfSubstitute = RtfSubstitute };
    }

    /// <summary>
    /// The families that are asked, in order, for a character this one lacks, each with this one as <see cref="Asked"/>. Null for none.
    /// </summary>
    internal PdfFontFamily[]? Fallback { get; private init; }

    /// <summary>For a family in the <see cref="Fallback"/> of another: that other one, which the text was given. A line is as high as that one makes it.</summary>
    internal PdfFontFamily? Asked { get; private init; }

    /// <summary>Whether text of this family can be next to text that is the same but for the font that has its characters.</summary>
    internal bool IsDivided => Fallback is not null || Asked is not null;

    /// <summary>
    /// The same family with others for the characters it lacks: a name in Japanese or a check mark in a text that is
    /// otherwise in this font. The others are asked in the order they are given. This family stays as it is.
    /// </summary>
    /// <remarks>
    /// <para>A character that this family has stays in it, but for the six signs that <see cref="Cousine"/> has from Arimo: the others are asked for these first. One that it lacks, or whose accent it cannot place, is
    /// taken from the first of the others that has all of it: with its accents, and an emoji as a whole. Only a joined emoji that none has as a whole is drawn as its parts, each from the first that has it. A space or a punctuation mark between two characters of one
    /// of the others is taken from that font too, and so is a bracket whose partner is.
    /// Where none has a character, it is drawn as without them, and the
    /// <see cref="PdfWarningKind.MissingCharacter"/> warning names all the fonts that were asked.</para>
    /// <para>The height of a line and the place of its letters are those of this family, whatever the others are. Bold and italic text
    /// has the bold or italic face of each family, imitated where a family has none. A font is put into the file only when a
    /// character is taken from it, and once however many families it is in.</para>
    /// <para>It is for the text of a <see cref="Document"/>. What is typed into a form field is in this family alone, as a field has one
    /// font, and RTF names this family alone. For text that is drawn there is <see cref="PdfFont.WithFallback"/>.</para>
    /// </remarks>
    /// <param name="families">The other families, the one to ask first at the front. They come after those this family has
    /// already, and each brings its own along. With none the result is this family.</param>
    /// <exception cref="ArgumentNullException"><paramref name="families"/> or one of them is null.</exception>
    /// <example>
    /// <code>
    /// // using NuxPdf; using NuxPdf.Layout;
    /// var dejaVu = PdfFontFamily.FromFiles("fonts/DejaVuSans.ttf", bold: "fonts/DejaVuSans-Bold.ttf");
    /// var doc = new Document { Font = PdfFontFamily.Tinos.WithFallback(dejaVu) };
    /// doc.AddSection().AddParagraph("Paid \u2713");   // the check mark is from DejaVu Sans
    /// doc.Save("paid.pdf");
    /// </code>
    /// </example>
    public PdfFontFamily WithFallback(params PdfFontFamily[] families)
    {
        ArgumentNullException.ThrowIfNull(families);
        var all = new List<PdfFontFamily>(Fallback ?? []);
        foreach (var family in families)
        {
            ArgumentNullException.ThrowIfNull(family, nameof(families));
            all.Add(family);
            if (family.Fallback is { } more) all.AddRange(more);
        }
        if (families.Length == 0) return this;
        var others = new PdfFontFamily[all.Count];
        var made = new PdfFontFamily(_regular, _bold, _italic, _boldItalic, asGiven: true) { _name = _name, RtfSubstitute = RtfSubstitute, Fallback = others };
        // Nobody else has seen them yet: from here on neither the family nor these change.
        for (int i = 0; i < others.Length; i++)
            others[i] = new PdfFontFamily(all[i]._regular, all[i]._bold, all[i]._italic, all[i]._boldItalic, asGiven: true) { _name = all[i]._name, RtfSubstitute = all[i].RtfSubstitute, Asked = made };
        return made;
    }

    /// <summary>A family of one face, with the fallback families of a font (<see cref="PdfFont.WithFallback"/>).</summary>
    internal static PdfFontFamily Of(PdfFont font) => font.Fallback is { } others ? OfFace(font.Face).WithFallback(others) : OfFace(font.Face);

    /// <summary>A family of one face and no other, for text that is drawn: there nothing looks for a bold face, and bold is imitated only where the font says so.</summary>
    internal static PdfFontFamily OfFace(PdfFontFace face) => new(new FaceSource.Given(face), null, null, null, asGiven: true);

    private bool HasBold => _bold is not null;
    private bool HasItalic => _italic is not null;
    private bool HasBoldItalic => _boldItalic is not null;

    /// <summary>
    /// Picks the face for a style and says which traits it lacks, so they can be imitated. Without this,
    /// asking for bold from a family that only has a regular file would silently give regular text.
    /// </summary>
    internal (PdfFontFace Face, bool FakeBold, bool FakeItalic) Resolve(bool bold, bool italic)
    {
        if (bold && italic)
            return HasBoldItalic ? (BoldItalic, false, false) : HasBold ? (Bold, false, true) : HasItalic ? (Italic, true, false) : (Regular, true, true);
        if (bold) return HasBold ? (Bold, false, false) : (Regular, true, false);
        if (italic) return HasItalic ? (Italic, false, false) : (Regular, false, true);
        return (Regular, false, false);
    }

    /// <summary>
    /// Arimo, the default font: a sans-serif with the character widths of Arial and Helvetica. Embedded in the PDF.
    /// Covers Latin, Greek, Cyrillic and Vietnamese.
    /// </summary>
    /// <exception cref="InvalidOperationException">NuxPdf.Fonts.dll is not deployed with the application.</exception>
    public static PdfFontFamily Arimo => BundledArimo.Value;
    /// <summary>
    /// Tinos: a serif with the character widths of Times New Roman. Embedded in the PDF.
    /// Covers Latin, Greek, Cyrillic and Vietnamese.
    /// </summary>
    /// <exception cref="InvalidOperationException">NuxPdf.Fonts.dll is not deployed with the application.</exception>
    public static PdfFontFamily Tinos => BundledTinos.Value;
    /// <summary>
    /// Cousine: a monospaced font with the character widths of Courier New. Embedded in the PDF.
    /// Covers Latin, Greek, Cyrillic and Vietnamese. Its signs for the currencies ₸, ₹, ₺, ₼, ₽ and ₾ are those of Arimo, made as wide as its other characters.
    /// </summary>
    /// <exception cref="InvalidOperationException">NuxPdf.Fonts.dll is not deployed with the application.</exception>
    public static PdfFontFamily Cousine => BundledCousine.Value;

    // The font files are read from the NuxPdf.Fonts assembly the first time a family is asked for, then kept.
    private static readonly Lazy<PdfFontFamily> BundledArimo = new(() => Bundled("Arimo", "Arial"));
    private static readonly Lazy<PdfFontFamily> BundledTinos = new(() => Bundled("Tinos", "Times New Roman"));
    private static readonly Lazy<PdfFontFamily> BundledCousine = new(() => Bundled("Cousine", "Courier New"));

    private static PdfFontFamily Bundled(string family, string rtfSubstitute)
    {
        try
        {
            return new(BundledFace(family, "Regular"), BundledFace(family, "Bold"), BundledFace(family, "Italic"), BundledFace(family, "BoldItalic"))
            {
                RtfSubstitute = rtfSubstitute,
            };
        }
        catch (Exception notLoaded) when (notLoaded is FileNotFoundException or FileLoadException or BadImageFormatException or TypeLoadException)
        {
            throw new InvalidOperationException(
                $"The built-in font {family} could not be loaded because NuxPdf.Fonts.dll is missing or damaged. " +
                "It is installed with the NuxPdf package and has to be deployed next to NuxPdf.dll. " +
                $"Without it, set {nameof(Document)}.{nameof(Document.Font)} to {nameof(PdfFontFamily)}.{nameof(PdfFontFamily.Helvetica)}, {nameof(PdfFontFamily)}.{nameof(PdfFontFamily.Times)}, {nameof(PdfFontFamily)}.{nameof(PdfFontFamily.Courier)} or a font of your own.", notLoaded);
        }
    }

    /// <summary>
    /// A built-in family for a field that Flatten draws in it, by its name: Arimo, Tinos or Cousine. Where NuxPdf.Fonts.dll
    /// is missing or damaged, the message says so for a form, as the advice of the families' own is for a document.
    /// A test gives <paramref name="load"/> to load the family another way, as one that fails.
    /// </summary>
    internal static PdfFontFamily BuiltInForForm(string family, Func<string, PdfFontFamily>? load = null)
    {
        try
        {
            return load?.Invoke(family) ?? family switch { "Cousine" => Cousine, "Tinos" => Tinos, _ => Arimo };
        }
        catch (InvalidOperationException missing) when (missing.InnerException is FileNotFoundException or FileLoadException or BadImageFormatException or TypeLoadException)
        {
            throw new InvalidOperationException(
                $"The form cannot be flattened, because a field is to be drawn in the built-in font {family}, and NuxPdf.Fonts.dll, which holds the built-in fonts, is missing or damaged. " +
                "Deploy NuxPdf.Fonts.dll with the program, next to NuxPdf.dll: it is installed with the NuxPdf package. Nothing has been changed.", missing.InnerException);
        }
    }

    /// <summary>Arimo for the value beneath a barcode that is drawn on a page, with a message for that where NuxPdf.Fonts.dll is missing or damaged.</summary>
    internal static PdfFontFamily BuiltInForBarcode(Func<PdfFontFamily>? load = null)
    {
        try
        {
            return load?.Invoke() ?? Arimo;
        }
        catch (InvalidOperationException missing) when (missing.InnerException is FileNotFoundException or FileLoadException or BadImageFormatException or TypeLoadException)
        {
            throw new InvalidOperationException(
                "The value of a barcode is drawn in the built-in font Arimo, and NuxPdf.Fonts.dll, which holds the built-in fonts, is missing or damaged. " +
                "Deploy NuxPdf.Fonts.dll with the program, next to NuxPdf.dll: it is installed with the NuxPdf package. " +
                $"Or draw the barcode with showText: false, and its value in another font with {nameof(PdfGraphics)}.{nameof(PdfGraphics.DrawString)}. Nothing has been drawn.", missing.InnerException);
        }
    }

    /// <summary>The same as <see cref="BuiltInForForm"/> for a field that SetValue draws, or null where NuxPdf.Fonts.dll is missing or damaged: the value is stored then all the same.</summary>
    internal static PdfFontFamily? BuiltInOrNull(string family, Func<string, PdfFontFamily>? load = null)
    {
        try
        {
            return BuiltInForForm(family, load);
        }
        catch (InvalidOperationException missing) when (missing.InnerException is FileNotFoundException or FileLoadException or BadImageFormatException or TypeLoadException)
        {
            return null;
        }
    }

    // Kept out of line. The runtime looks for the NuxPdf.Fonts assembly when it first compiles a method that
    // names a type from it, so that has to happen inside a call that Bundled can catch.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    internal static PdfFontFace BundledFace(string family, string style) =>
        new Fonts.TrueTypeFontFace(Fonts.BundledFontFiles.Read($"{family}-{style}"), 0, Fonts.CousineSigns.For($"{family}-{style}"));   // Read gives a new array; the face keeps it

    /// <summary>The standard Helvetica faces. Not embedded: the viewer draws them with a font of its own.</summary>
    public static PdfFontFamily Helvetica { get; } = new(PdfFontFace.Helvetica, PdfFontFace.HelveticaBold, PdfFontFace.HelveticaOblique, PdfFontFace.HelveticaBoldOblique);
    /// <summary>The standard Times faces. Not embedded: the viewer draws them with a font of its own.</summary>
    public static PdfFontFamily Times { get; } = new(PdfFontFace.TimesRoman, PdfFontFace.TimesBold, PdfFontFace.TimesItalic, PdfFontFace.TimesBoldItalic);
    /// <summary>The standard Courier faces. Not embedded: the viewer draws them with a font of its own.</summary>
    public static PdfFontFamily Courier { get; } = new(PdfFontFace.Courier, PdfFontFace.CourierBold, PdfFontFace.CourierOblique, PdfFontFace.CourierBoldOblique);
}
