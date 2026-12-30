using System.Text;
using NuxPdf.Objects;

namespace NuxPdf;

/// <summary>A typeface: one of the standard PDF fonts, a built-in font, or a font loaded from a file.</summary>
/// <remarks>
/// A face does not change after it is made, so any number of documents and threads can use one face at the
/// same time. Load a font once and keep it: every face that is loaded is a font of its own to a document.
/// A program does not derive a face of its own: <see cref="FromFile"/> and <see cref="FromBytes"/> load one.
/// </remarks>
public abstract class PdfFontFace
{
    private protected PdfFontFace() { }

    /// <summary>
    /// The font's PostScript name, such as "Helvetica-Bold" or "DejaVuSans": the name the PDF refers to the font by.
    /// It names one style; <see cref="FamilyName"/> is the name the styles of a typeface share.
    /// </summary>
    public abstract string Name { get; }
    /// <summary>The typeface family, such as "Noto Sans"; used when exporting to formats that refer to fonts by name.</summary>
    /// <remarks>
    /// For a font that is loaded from a file it is the font's typographic family (name 16 of the file), or its
    /// family of four styles (name 1) when it has none. A font spells a name for several systems and
    /// languages; the spelling is the one for Windows in US English, then another English one for Windows, one
    /// for Unicode, the English one for the Macintosh, any other one for Windows, whatever their order in the
    /// file. It is the name a font collection lists the font under. A font with no family name has its
    /// PostScript name here.
    /// </remarks>
    public virtual string FamilyName => Name;
    /// <summary>Height above the baseline as a fraction of the font size.</summary>
    public abstract double Ascent { get; }
    /// <summary>Depth below the baseline as a positive fraction of the font size.</summary>
    public abstract double Descent { get; }
    /// <summary>The height of a capital without an accent, as a fraction of the font size.</summary>
    internal virtual double CapHeight => 0.7;
    /// <summary>Recommended distance between baselines as a fraction of the font size.</summary>
    public abstract double LineHeightFactor { get; }

    /// <summary>Advance width of a Unicode code point as a fraction of the font size.</summary>
    public abstract double GetAdvance(int codePoint);

    internal abstract FontBinding Bind(PdfDocument doc);

    // The fourteen fonts every PDF viewer provides; they are referenced, not embedded.
    /// <summary>
    /// The standard sans-serif font, regular. The viewer supplies it, nothing is embedded, and a character outside
    /// Windows-1252 is drawn as '?'.
    /// </summary>
    public static PdfFontFace Helvetica => Fonts.StandardFontFace.Get("Helvetica");
    /// <summary>The bold of <see cref="Helvetica"/>, with the same limits: not embedded, Windows-1252 only.</summary>
    public static PdfFontFace HelveticaBold => Fonts.StandardFontFace.Get("Helvetica-Bold");
    /// <summary>
    /// The slanted style of <see cref="Helvetica"/>, its italic, with the same limits: not embedded, Windows-1252
    /// only.
    /// </summary>
    public static PdfFontFace HelveticaOblique => Fonts.StandardFontFace.Get("Helvetica-Oblique");
    /// <summary>
    /// The bold and slanted style of <see cref="Helvetica"/>, with the same limits: not embedded, Windows-1252 only.
    /// </summary>
    public static PdfFontFace HelveticaBoldOblique => Fonts.StandardFontFace.Get("Helvetica-BoldOblique");
    /// <summary>
    /// The standard serif font, regular. The viewer supplies it, nothing is embedded, and a character outside
    /// Windows-1252 is drawn as '?'.
    /// </summary>
    public static PdfFontFace TimesRoman => Fonts.StandardFontFace.Get("Times-Roman");
    /// <summary>
    /// The bold of <see cref="TimesRoman"/>, with the same limits: not embedded, Windows-1252 only.
    /// </summary>
    public static PdfFontFace TimesBold => Fonts.StandardFontFace.Get("Times-Bold");
    /// <summary>
    /// The italic of <see cref="TimesRoman"/>, with the same limits: not embedded, Windows-1252 only.
    /// </summary>
    public static PdfFontFace TimesItalic => Fonts.StandardFontFace.Get("Times-Italic");
    /// <summary>
    /// The bold italic of <see cref="TimesRoman"/>, with the same limits: not embedded, Windows-1252 only.
    /// </summary>
    public static PdfFontFace TimesBoldItalic => Fonts.StandardFontFace.Get("Times-BoldItalic");
    /// <summary>
    /// The standard typewriter font, regular: every character is 0.6 of the font size wide. The viewer supplies it,
    /// nothing is embedded, and a character outside Windows-1252 is drawn as '?'.
    /// </summary>
    public static PdfFontFace Courier => Fonts.StandardFontFace.Get("Courier");
    /// <summary>
    /// The bold of <see cref="Courier"/>, with the same character widths and limits: not embedded, Windows-1252 only.
    /// </summary>
    public static PdfFontFace CourierBold => Fonts.StandardFontFace.Get("Courier-Bold");
    /// <summary>
    /// The slanted style of <see cref="Courier"/>, its italic, with the same character widths and limits: not
    /// embedded, Windows-1252 only.
    /// </summary>
    public static PdfFontFace CourierOblique => Fonts.StandardFontFace.Get("Courier-Oblique");
    /// <summary>
    /// The bold and slanted style of <see cref="Courier"/>, with the same character widths and limits: not embedded,
    /// Windows-1252 only.
    /// </summary>
    public static PdfFontFace CourierBoldOblique => Fonts.StandardFontFace.Get("Courier-BoldOblique");

    /// <summary>Loads a font file. TrueType outlines are embedded as a subset of the glyphs actually used.</summary>
    /// <remarks>
    /// The file is checked as it is loaded: its list of tables, its names, its character map, its glyph index,
    /// its kerning and the character identifiers of a CID-keyed font. A font that loads can be measured with, drawn with and saved without the file being
    /// the reason for an exception later.
    /// </remarks>
    /// <param name="path">A TrueType (.ttf), OpenType (.otf) or TrueType collection (.ttc) file.</param>
    /// <param name="faceIndex">Which font of a collection to load, counted from 0. For a file of one font it is 0.</param>
    /// <exception cref="PdfNotSupportedException">The file is not a font that can be used, or it is damaged. The message says what was found.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The file has no font of the index <paramref name="faceIndex"/>: it is a collection of fewer fonts, or a
    /// file of one font and the index is not 0.
    /// </exception>
    public static PdfFontFace FromFile(string path, int faceIndex = 0) => FromOwnedBytes(File.ReadAllBytes(path), faceIndex);

    /// <summary>
    /// Loads a font from the bytes of its file. The bytes are copied, so changing the array afterwards does not
    /// change the font.
    /// </summary>
    /// <param name="font">The content of a TrueType (.ttf), OpenType (.otf) or TrueType collection (.ttc) file.</param>
    /// <param name="faceIndex">Which font of a collection to load, counted from 0. For the bytes of one font it is 0.</param>
    /// <exception cref="PdfNotSupportedException">The bytes are not a font that can be used, or the font is damaged. The message says what was found.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The bytes have no font of the index <paramref name="faceIndex"/>: they are a collection of fewer fonts,
    /// or one font and the index is not 0.
    /// </exception>
    public static PdfFontFace FromBytes(byte[] font, int faceIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(font);
        return FromOwnedBytes((byte[])font.Clone(), faceIndex);
    }

    /// <summary>
    /// Makes a face from bytes that nothing else holds: the face keeps the array, without copying it, and reads
    /// from it for as long as it lives.
    /// </summary>
    /// <remarks>
    /// No exception is caught here and passed off as a damaged font: the face checks what it reads, and says
    /// what it found.
    /// </remarks>
    internal static PdfFontFace FromOwnedBytes(byte[] font, int faceIndex = 0) => new Fonts.TrueTypeFontFace(font, faceIndex);

    /// <summary>
    /// Whether the font's pair kerning is applied (embedded fonts only). True for a face as it is loaded; false
    /// for the one that <see cref="WithKerning"/> gives for <c>false</c>.
    /// </summary>
    public bool Kerning => _applyKerning;
    // Written by WithKerning alone, on a copy that nothing else has seen yet.
    private bool _applyKerning = true;
    // The same font with the other setting. Made the first time it is asked for, then kept; the two name each other.
    private PdfFontFace? _twin;

    /// <summary>
    /// The same font with pair kerning switched on or off. This face stays as it is. There is one face for each
    /// setting: asking again gives the same object, and asking it for the other setting gives this face back.
    /// The two are one font in a document, which embeds it once however many of its texts are kerned.
    /// </summary>
    public PdfFontFace WithKerning(bool kerning)
    {
        if (kerning == _applyKerning) return this;
        var twin = Volatile.Read(ref _twin);
        if (twin is null)
        {
            // Everything a face holds is either never written after its constructor or made for many threads,
            // so the copy can share all of it.
            var made = (PdfFontFace)MemberwiseClone();
            made._applyKerning = kerning;
            made._twin = this;
            // Threads that get here together each make a copy. One copy is kept, and all of them return it.
            twin = Interlocked.CompareExchange(ref _twin, made, null) ?? made;
        }
        return twin;
    }

    /// <summary>
    /// The face as it was loaded: this one, or the one this was made from by <see cref="WithKerning"/>. A
    /// document keeps its font object and its subset for this face, so both settings share them.
    /// </summary>
    internal PdfFontFace Loaded => _applyKerning ? this : _twin!;

    /// <summary>
    /// What this face draws for a code point: a tab and what breaks a line (U+000A to U+000D, U+2028, U+2029) become
    /// a space, so that a text on one line keeps its words apart. A paragraph breaks its lines before it comes here.
    /// Other control characters are dropped (-1), and so is what <see cref="Steered"/> drops. Everything else is drawn
    /// as <see cref="Steered"/> has it. U+0085 is no space: it is nearly always an ellipsis of Windows-1252 that was
    /// read as ISO-8859-1, and the warning about a missing character says so.
    /// </summary>
    internal int Printable(int codePoint) =>
        codePoint is >= 32 and < 0x7F ? codePoint
        : codePoint is >= '\t' and <= '\r' or 0x2028 or 0x2029 ? ' '
        : codePoint < 32 || codePoint == 0x7F ? -1 : Steered(codePoint);

    /// <summary>
    /// The text with "\r\n" as one character, so that the two become one space on a single line. A text without a
    /// carriage return, as nearly every text is, comes back as it is.
    /// </summary>
    internal static string LineEndsAsOne(string text) => text.Contains('\r') ? text.Replace("\r\n", "\n", StringComparison.Ordinal) : text;

    /// <summary>
    /// The one place where the characters that only steer the layout are taken out before they reach a font. The
    /// soft hyphen, the zero-width space and the word joiner are never drawn (-1). A non-breaking hyphen or a
    /// hyphen (U+2011, U+2010) that the face does not have is drawn as a hyphen-minus, a no-break space (U+00A0)
    /// as a space, and a narrow no-break space (U+202F) as a no-break space, or a space. So is a line or paragraph
    /// separator (U+2028, U+2029), for what does not go through <see cref="Printable"/>. A character that is default-ignorable in Unicode is dropped, also where
    /// the face has a glyph for it: such a glyph is a sign for people who edit text, as a box with "FSI" is. Only the
    /// Hangul fillers are drawn when the face has them, as their glyphs are blanks with a width. Every other code point is
    /// returned as it is.
    /// </summary>
    internal int Steered(int codePoint) => codePoint switch
    {
        0xAD or 0x200B or 0x2060 => -1,
        0x2010 or 0x2011 => Has(codePoint) ? codePoint : '-',
        0xA0 or 0x2028 or 0x2029 => Has(codePoint) ? codePoint : ' ',
        0x202F => Has(codePoint) ? codePoint : Has(0xA0) ? 0xA0 : ' ',
        < 0x34F => codePoint,
        _ => IsNeverShown(codePoint) && !(IsFiller(codePoint) && Has(codePoint)) ? -1 : codePoint,
    };

    /// <summary>The Hangul fillers: default-ignorable, and a blank of the width of a letter in a font that has them.</summary>
    internal static bool IsFiller(int codePoint) => codePoint is 0x115F or 0x1160 or 0x3164 or 0xFFA0;

    /// <summary>
    /// Whether a code point is default-ignorable (Unicode, DerivedCoreProperties): what a text may hold that shows
    /// nothing of its own. It is derived as Unicode derives it, from the
    /// format characters (Cf), which .NET knows, without those Unicode takes out, and with the variation selectors and
    /// the other default-ignorable code points, which .NET does not know and are listed here.
    /// </summary>
    internal static bool IsNeverShown(int codePoint)
    {
        // The blocks of the scripts most text is in hold none of them: Latin, Greek, Cyrillic, Hebrew, the Indic
        // scripts, Vietnamese, CJK. They are answered without a look-up.
        if (codePoint < 0x600) return codePoint == 0x34F;
        if (codePoint is (>= 0x900 and < 0x115F) or (>= 0x1161 and < 0x17B4) or (>= 0x1E00 and < 0x200B) or (>= 0x2070 and < 0x3164) or (>= 0x3165 and < 0xFE00))
            return false;
        switch (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(codePoint))
        {
            case System.Globalization.UnicodeCategory.Format:
                // Format characters that are shown: the prepended concatenation marks, the interlinear annotation
                // characters and the Egyptian hieroglyph format controls.
                return codePoint is not ((>= 0x600 and <= 0x605) or 0x6DD or 0x70F or 0x890 or 0x891 or 0x8E2 or 0x110BD or 0x110CD
                    or (>= 0xFFF9 and <= 0xFFFB) or (>= 0x13430 and <= 0x1343F));
        }
        // Other_Default_Ignorable_Code_Point and Variation_Selector, and what is unassigned in their blocks.
        return codePoint is 0x34F or 0x115F or 0x1160 or 0x17B4 or 0x17B5 or (>= 0x180B and <= 0x180F) or 0x2065 or 0x3164
            or (>= 0xFE00 and <= 0xFE0F) or 0xFFA0 or (>= 0xFFF0 and <= 0xFFF8) or (>= 0xE0000 and <= 0xE0FFF);
    }

    /// <summary>
    /// The code point this face would draw for a character and has no glyph for, or -1 when there is none: the
    /// character is drawn as itself or as something else the face has, or not drawn at all.
    /// </summary>
    internal int Missing(int codePoint)
    {
        int drawn = Printable(codePoint);
        return drawn >= 0 && !Has(drawn) ? drawn : -1;
    }

    /// <summary>
    /// Whether the font can show every character of a text: whether drawing the text with it gives no
    /// <see cref="PdfWarningKind.MissingCharacter"/> warning. A standard font has the characters of
    /// Windows-1252; a font from a file, those it has glyphs for, except those it has only in color. Characters that are never drawn (the
    /// soft hyphen, zero-width and other default-ignorable characters) and those drawn another way (a no-break space
    /// or hyphen the font lacks) are not missing. A line break and a tab count as the space that
    /// <see cref="PdfGraphics.DrawString"/> draws for them, so they are missing only from a font without a space. A surrogate pair is one character; a
    /// surrogate without its other half stands for U+FFFD. A letter and the marks after it are one character where the
    /// font has that; a mark that is left over is missing where the font places it beside the letter and not on it.
    /// </summary>
    /// <param name="text">The text, as it would be drawn.</param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    public bool CanDisplay(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (HasAscii && System.Text.Ascii.IsValid(text)) return true;
        text = Joined(text);
        bool marks = Fonts.JoinedCharacters.HasMarks(text);
        var placed = marks ? Fonts.LetterWithMarks.In(text, this) : null;
        int before = -1, at = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (marks && IsBeside(rune.Value, ref before) && !Fonts.LetterWithMarks.ArePlacedAt(placed, at) || Missing(rune.Value) >= 0) return false;
            at += rune.Utf16SequenceLength;
        }
        return true;
    }

    /// <summary>
    /// Whether the face has every character of a text by itself. The built-in Cousine has six signs of money from Arimo (NUXPDF-298): <see cref="CanDisplay"/> says yes to them, and
    /// where a program names other fonts for what is missing, these are asked first.
    /// </summary>
    internal bool HasItself(string text)
    {
        if (!CanDisplay(text)) return false;
        foreach (var rune in text.EnumerateRunes()) if (IsBorrowed(rune.Value)) return false;
        return true;
    }

    /// <summary>Whether a character of the face is from another font.</summary>
    internal virtual bool IsBorrowed(int codePoint) => false;

    /// <summary>
    /// The text as this face draws it: with each letter and the marks after it as one character, where the face has that
    /// character. Everything that measures or draws a text takes it from here, so that the two agree.
    /// </summary>
    internal string Joined(string text) => Fonts.JoinedCharacters.In(text, this);

    /// <summary>
    /// Whether a character of a joined text is a mark that is drawn beside the letter it belongs to. The characters of a
    /// text are asked about in order: <paramref name="before"/> is the letter the next mark belongs to, and -1 where
    /// there is none, as at the start of a text or a line and after a space, where a mark is shown by itself. It is 0
    /// for a letter in a text before this one. Marks of a letter written from right to left, such as the points of Hebrew,
    /// do not count: a font has them where they belong when the text runs that way, and the warning about that covers them.
    /// </summary>
    internal bool IsBeside(int codePoint, ref int before)
    {
        // No mark comes before U+0300.
        if (codePoint >= 0x300)
            switch (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(codePoint))
            {
                case System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.EnclosingMark:
                    return before >= 0 && !IsNeverShown(codePoint) && PlacesBeside(codePoint) && !(before == 0 ? codePoint is >= 0x590 and <= 0x8FF : PdfDocument.IsRightToLeft(before));
                // A spacing mark stands beside its letter by its nature.
                case System.Globalization.UnicodeCategory.SpacingCombiningMark: return false;
                case System.Globalization.UnicodeCategory.SpaceSeparator or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator:
                    before = -1;
                    return false;
            }
        int drawn = Printable(codePoint);
        if (drawn >= 0) before = drawn is ' ' or 0xA0 ? -1 : drawn;
        return false;
    }

    /// <summary>Whether the face has a glyph for a mark that stands beside the character drawn before it, and not on it.</summary>
    internal virtual bool PlacesBeside(int mark) => false;

    /// <summary>Whether a mark lies in the same place as a part of the letter it is drawn after, or null where the face cannot tell. The boxes of the two are compared.</summary>
    internal virtual bool? MarkMeets(int letter, int mark) => null;

    /// <summary>Whether the file of this face has its bold one too, as a font with all weights in one file has.</summary>
    internal virtual bool HasBoldInFile => false;
    /// <summary>That bold face, made when it is first asked for; this face where there is none.</summary>
    internal virtual PdfFontFace BoldInFile => this;
    /// <summary>Why the font is drawn in the weight its outlines are stored in, where that is not what was wanted; or null.</summary>
    internal virtual string? WeightProblem => null;

    /// <summary>Whether the face has a glyph for every printable ASCII character, so that a text of ASCII alone lacks nothing.</summary>
    internal virtual bool HasAscii => false;

    /// <summary>The text without the characters that only steer the layout and are never drawn: for a bookmark title or the label of a link.</summary>
    internal static string WithoutSteering(string text) =>
        text.AsSpan().IndexOfAny('\u00AD', '\u200B', '\u2060') < 0 ? text : text.Replace("\u00AD", "").Replace("\u200B", "").Replace("\u2060", "");

    /// <summary>Whether the face has a glyph of its own for a code point. A face that cannot say answers yes.</summary>
    internal virtual bool Has(int codePoint) => true;

    /// <summary>Whether the font has a character in color and not as an outline, so that it counts as missing: <see cref="Has"/> says no.</summary>
    internal virtual bool HasOnlyInColor(int codePoint) => false;

    /// <summary>Kerning between two code points as a fraction of the font size.</summary>
    internal virtual double GetKerning(int leftCodePoint, int rightCodePoint) => 0;

    /// <summary>The font that draws a character: this one, but where several draw a text together (<see cref="FontsInOrder"/>).</summary>
    internal virtual PdfFontFace For(int codePoint) => this;

    /// <summary>How far the origin of a mark is from that of its letter, in units of the font size; null where the font does not say.</summary>
    internal virtual (double X, double Y)[]? PlacesOfMarks(int[] letterAndMarks) => null;

    /// <summary>A letter and the marks after it as the face draws them, or null where it draws them one after the other as any characters.</summary>
    internal virtual Fonts.LetterWithMarks? WithMarks(string letterAndMarks) => null;

    /// <summary>Whether a character is an accent that the font gives a width and that takes none, as it stands on its letter.</summary>
    internal virtual bool TakesNoRoom(int codePoint) => false;

    /// <summary>
    /// The advance width of a code point that a reader of the file goes by, as a fraction of the font size: the
    /// one the file gives the font, which can be rounded. A reader places each character after the one before by it.
    /// </summary>
    internal virtual double WrittenAdvance(int codePoint) => GetAdvance(codePoint);
}

/// <summary>
/// Where a font family gets one of its faces from: a face that was given to it, or a font of a
/// <see cref="PdfFontCollection"/>, which is loaded the first time the face is asked for.
/// </summary>
internal abstract class FaceSource
{
    /// <summary>The face. Every call gives the same object, on every thread.</summary>
    public abstract PdfFontFace Face { get; }

    /// <summary>A face that is there already.</summary>
    public sealed class Given(PdfFontFace face) : FaceSource
    {
        public override PdfFontFace Face => face;
        public override bool HasBold => face.HasBoldInFile;
    }

    /// <summary>The bold face in the file of another one, for a font with all weights in one file.</summary>
    public sealed class BoldOf(FaceSource regular) : FaceSource
    {
        public override PdfFontFace Face => regular.Face.BoldInFile;
    }

    /// <summary>Whether the file of the face has the bold one too, known without loading it.</summary>
    public virtual bool HasBold => false;
    /// <summary>The bold face in the same file, or null.</summary>
    public FaceSource? Bold => HasBold ? new BoldOf(this) : null;
}

/// <summary>Per-document state of a font face: its resource and the text encoder.</summary>
internal abstract class FontBinding
{
    public PdfRef Ref { get; } = new(PdfNull.Instance);
    /// <summary>
    /// Appends the text-showing operation (operand and Tj or TJ operator) for the given text. Whether the font's
    /// pair kerning is applied is said with each text, because one binding serves the face that was loaded and
    /// the one <see cref="PdfFontFace.WithKerning"/> gives for it.
    /// </summary>
    public abstract void Encode(string text, StringBuilder sb, bool kerning);
    /// <summary>The same for one glyph of a letter with marks. Only a face that has such letters (<see cref="PdfFontFace.WithMarks"/>) is asked.</summary>
    public virtual void Encode(Fonts.LetterWithMarks.Glyph glyph, StringBuilder sb) => throw new NotSupportedException();
    /// <summary>Called right before saving so the font objects reflect everything drawn.</summary>
    public virtual void Finish() { }
    /// <summary>How many glyphs text has given the font so far: what <see cref="Forget"/> goes back to.</summary>
    public virtual int Mark() => 0;
    /// <summary>Takes out the glyphs given after the mark, for a call that drew and was then refused.</summary>
    public virtual void Forget(int mark) { }
    /// <summary>Another number whenever the font would be saved otherwise than before.</summary>
    public virtual long Version => 0;
    /// <summary>As <see cref="Finish"/>, but the objects are made when somebody asks for them, and only if something changed.</summary>
    public virtual void FinishWhenAsked() { }
    /// <summary>Whether the objects say what the font makes them say: a program can reach them through the resources of a page.</summary>
    public virtual bool IsAsMade => false;
    /// <summary>An empty font of the same face, for a copy or for what merged documents share. Null for a font that is so small that it is copied like any object.</summary>
    public virtual FontBinding? ForMerged() => null;
    /// <summary>Whether each glyph that both fonts have stands for the same text in both.</summary>
    public virtual bool Fits(FontBinding other) => false;
    /// <summary>What the font is saved with now: another object once that has changed, and the same one in a copy.</summary>
    public virtual object Glyphs => this;
    /// <summary>Has the glyphs of another font of the same face from now on, and no others.</summary>
    public virtual void BecomeCopyOf(FontBinding other) { }
    /// <summary>Adds the glyphs that another font of the same face is saved with, except those that are here already.</summary>
    public virtual void Take(FontBinding other) { }
    /// <summary>
    /// Whether the font is saved with the letters a person may type besides those that were drawn: it is named by the
    /// default appearance of a form field, by which a viewer draws the field anew when its value is edited.
    /// </summary>
    public bool ForTyping { get; set; }
    /// <summary>How many glyphs of a font with all weights in one file are saved as they are stored, as what the file has for their weight cannot be read. The outlines are made for it.</summary>
    public virtual int LeftAsStored => 0;
    /// <summary>The page the font was first used on.</summary>
    public PdfPage? FirstOn { get; set; }
}

/// <summary>A font face at a specific size. It does not change after it is made, so documents and threads can share one.</summary>
public sealed class PdfFont
{
    /// <summary>The typeface that text in this font is drawn with.</summary>
    public PdfFontFace Face { get; }
    /// <summary>The font size in points.</summary>
    public double Size { get; }

    /// <summary>Makes a font to draw and measure with out of a typeface and a size.</summary>
    /// <param name="face">The typeface, such as <c>PdfFontFamily.Arimo.Bold</c> or one that
    /// <see cref="PdfFontFace.FromFile"/> loaded.</param>
    /// <param name="size">The font size in points, 0 or more.</param>
    /// <exception cref="ArgumentOutOfRangeException">The size is below 0, larger than 2,147,483,647 or not a number.</exception>
    public PdfFont(PdfFontFace face, double size)
    {
        ArgumentNullException.ThrowIfNull(face);
        Face = face;
        Size = GivenNumber.Size(size, "The size of text", nameof(size));
    }

    /// <summary>
    /// A font that takes what its face lacks from other families, or one of those in a line of the font that was asked for.
    /// </summary>
    /// <param name="like">The size, and how the letters look.</param>
    /// <param name="line">The face whose height the line has.</param>
    /// <param name="fallback">The families that are asked for a character the face lacks, or null.</param>
    /// <param name="bold">Whether the bold face of those families is meant.</param>
    /// <param name="italic">Whether their italic face is.</param>
    /// <param name="divided">Its texts are divided among the fonts already: each is measured in this face, as it is drawn. The others are then only named.</param>
    internal PdfFont(PdfFont like, PdfFontFace line, PdfFontFamily[]? fallback, bool bold, bool italic, bool divided = false)
    {
        (Face, Size, SyntheticBold, SyntheticItalic, LetterSpacing) = (like.Face, like.Size, like.SyntheticBold, like.SyntheticItalic, like.LetterSpacing);
        _with = new With(line, fallback, bold, italic, divided);
    }

    // Null for nearly every font.
    private readonly With? _with;
    private sealed record With(PdfFontFace Line, PdfFontFamily[]? Fallback, bool Bold, bool Italic, bool Divided);
    private PdfFontFace Line => _with is null ? Face : _with.Line;

    /// <summary>The families that are asked, in order, for a character the face lacks. Null for none.</summary>
    internal PdfFontFamily[]? Fallback => _with?.Fallback;

    /// <summary>
    /// The same font with others for the characters it lacks, to draw and measure with: a name in Japanese or a check mark in a
    /// text that is otherwise in this font. The others are asked in the order they are given. This font stays as it is.
    /// </summary>
    /// <remarks>
    /// The rules are those of <see cref="PdfFontFamily.WithFallback"/>, which is for the text of a <see cref="Layout.Document"/>.
    /// The size is that of this font, and <see cref="Face"/>, <see cref="Ascent"/>, <see cref="Descent"/> and
    /// <see cref="LineHeight"/> stay those of its own face. <see cref="MeasureWidth"/> measures each character in the font it is
    /// drawn in. Nothing looks for a bold face here: give one with a bold font. <see cref="SyntheticBold"/> and
    /// <see cref="SyntheticItalic"/> imitate the style in all the faces alike.
    /// </remarks>
    /// <param name="faces">The other faces, the one to ask first at the front. They come after those this font has already.
    /// With none the result is this font.</param>
    /// <exception cref="ArgumentNullException"><paramref name="faces"/> or one of them is null.</exception>
    /// <example>
    /// <code>
    /// // using NuxPdf;
    /// var pdf = new PdfDocument();
    /// var g = pdf.AddPage().Graphics;
    /// var font = new PdfFont(PdfFontFamily.Arimo.Bold, 28).WithFallback(PdfFontFace.FromFile("fonts/DejaVuSans-Bold.ttf"));
    /// g.DrawString("Ben Okafor \u2713", font, PdfColor.Black, 72, 72);
    /// pdf.Save("badge.pdf");
    /// </code>
    /// </example>
    public PdfFont WithFallback(params PdfFontFace[] faces)
    {
        ArgumentNullException.ThrowIfNull(faces);
        foreach (var face in faces) ArgumentNullException.ThrowIfNull(face, nameof(faces));
        return faces.Length == 0 ? this
            : new PdfFont(this, Line, [.. Fallback ?? [], .. faces.Select(PdfFontFamily.OfFace)], Fallback is null ? SyntheticBold : _with!.Bold, Fallback is null ? SyntheticItalic : _with!.Italic);
    }

    /// <summary>The same font at another size.</summary>
    internal PdfFont At(double size)
    {
        var font = new PdfFont(Face, size) { SyntheticBold = SyntheticBold, SyntheticItalic = SyntheticItalic, LetterSpacing = LetterSpacing };
        return _with is null ? font : new PdfFont(font, _with.Line, _with.Fallback, _with.Bold, _with.Italic, _with.Divided);
    }

    /// <summary>The faces that are asked for a character the face lacks, or null where there are none.</summary>
    internal PdfFontFace[]? FallbackFaces() => Fallback?.Select(family => family.Get(_with!.Bold, _with.Italic)).DistinctBy(face => face.Name).ToArray();

    /// <summary>
    /// A text of one line in the parts that each have one font (<see cref="Fonts.FontRuns"/>), in order: this one without its fallback, or one of those.
    /// </summary>
    internal IEnumerable<(string Text, PdfFont Font)> Parts(string text)
    {
        var fonts = new PdfFont?[Fallback!.Length + 1];
        PdfFont Of(int k)
        {
            if (fonts[k] is { } known) return known;
            if (k == 0) return fonts[0] = new PdfFont(this, Line, Fallback, _with!.Bold, _with.Italic, divided: true);
            var (face, thicker, slanted) = Fallback[k - 1].Resolve(_with!.Bold, _with.Italic);
            return fonts[k] = new PdfFont(new PdfFont(face, Size) { SyntheticBold = thicker, SyntheticItalic = slanted, LetterSpacing = LetterSpacing }, Line, null, false, false);
        }
        var taken = Fonts.FontRuns.Divide(text, fonts.Length, (_, k) => Of(k).Face);
        for (int from = 0, to; from < text.Length; from = to)
        {
            to = Fonts.FontRuns.End(taken, from);
            yield return (text[from..to], Of(taken[from]));
        }
    }

    /// <summary>Thickens the glyphs to imitate bold when no bold font file is available.</summary>
    public bool SyntheticBold { get; init; }
    /// <summary>Slants the glyphs to imitate italic when no italic font file is available.</summary>
    public bool SyntheticItalic { get; init; }
    /// <summary>Space after each character that is drawn, in points (<see cref="Layout.TextStyle.LetterSpacing"/>).</summary>
    internal double LetterSpacing { get; init; }

    /// <summary>
    /// How far the font reaches above the baseline, in points. Text whose top is to be at y has its baseline at y +
    /// Ascent.
    /// </summary>
    public double Ascent => Line.Ascent * Size;
    /// <summary>How far the font reaches below the baseline, in points, as a positive number.</summary>
    public double Descent => Line.Descent * Size;
    /// <summary>
    /// The distance in points from one baseline to the next that the font recommends:
    /// <see cref="PdfFontFace.LineHeightFactor"/> times the size.
    /// </summary>
    public double LineHeight => Line.LineHeightFactor * Size;

    /// <summary>The width of a text in points, as it is drawn in one piece: with the font's kerning between its characters.</summary>
    /// <remarks>
    /// The soft hyphen, the zero-width space and the word joiner are not drawn and have no width. A hyphen or a
    /// non-breaking hyphen (U+2010, U+2011) that the font does not have is as wide as "-", a no-break space it
    /// does not have as wide as a space, and a narrow no-break space (U+202F) it does not have as wide as its
    /// no-break space. Other characters that show nothing (default-ignorable in Unicode, such as the zero-width joiner
    /// and the marks of direction) are not drawn either and have no width. Each line break and each tab is
    /// as wide as a space, as <see cref="PdfGraphics.DrawString"/> draws it; "\r\n" is one line break. A letter and
    /// the marks after it (U+0301, for example) are as wide as the one character that is both, where the font has it.
    /// </remarks>
    public double MeasureWidth(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (_with is { Fallback: not null, Divided: false } && WidthInParts(text) is { } parts) return parts;
        double w = 0;
        int previous = -1;
        foreach (var rune in PdfFontFace.LineEndsAsOne(Face.Joined(text)).EnumerateRunes())
        {
            int cp = Face.Printable(rune.Value);
            if (cp < 0) continue;
            if (previous >= 0) w += Face.GetKerning(previous, cp);
            w += Face.GetAdvance(cp);
            previous = cp;
        }
        return LetterSpacing == 0 ? w * Size : w * Size + LetterSpacing * Drawn(text);
    }

    // How many characters of a text are drawn, each of which has the letter spacing after it.
    private int Drawn(string text)
    {
        int count = 0;
        foreach (var rune in PdfFontFace.LineEndsAsOne(Face.Joined(text)).EnumerateRunes()) if (Face.Printable(rune.Value) >= 0) count++;
        return count;
    }

    // The width of a text that is drawn in several fonts; null where all of it is in the one face. (A method of its own, so that text
    // in a font without fallback is measured as fast as ever: most of the time of a layout goes into measuring.)
    private double? WidthInParts(string text) => Face.HasItself(text) ? null : Parts(text).Sum(part => part.Font.MeasureWidth(part.Text));
}
