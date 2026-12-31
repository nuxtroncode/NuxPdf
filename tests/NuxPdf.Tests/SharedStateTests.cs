using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Fonts;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-90. Nothing that every document of the process shares can be changed: no static field that can be
/// assigned or written into, no static event, nothing kept per thread or per asynchronous flow. What the library
/// keeps for the whole process is built-in data, loaded once, and it is listed here with the reason it is safe.
/// </summary>
public static class SharedStateTests
{
    private static readonly Assembly Library = typeof(PdfDocument).Assembly;

    // ---- the styles of a paragraph outside a document --------------------------------------------

    /// <summary>A value of the type of a property of a style, to try to set.</summary>
    private static object? ValueFor(Type type) =>
        type == typeof(double?) ? 99.0
        : type == typeof(bool?) ? true
        : type == typeof(int?) ? 3
        : type == typeof(PdfFontFamily) ? PdfFontFamily.Courier
        : type == typeof(PdfColor?) ? PdfColor.Red
        : type == typeof(TextAlignment?) ? TextAlignment.Center
        : type == typeof(Borders) ? Borders.None
        : type == typeof(string) ? "fr"
        : type == typeof(ParagraphStyle) ? null
        : throw new InvalidOperationException($"The test has no value for a property of type {type}: add one.");

    [Fact]
    public static void TheStylesOfAParagraphOutsideADocumentCannotBeChanged()
    {
        // Text drawn on a page is laid out with these styles, and so is every paragraph that is in no document.
        // They are one object for the whole process.
        var shared = ParagraphStyleCollection.Default;
        Equal(6.0, new Paragraph("Loose").SpaceAfter, "the space after a loose paragraph, before");

        var settable = typeof(ParagraphStyle).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(property => property.SetMethod is { IsPublic: true }).ToArray();
        True(settable.Length >= 20, $"the style has its settable properties: {settable.Length}");
        foreach (var style in shared)
            foreach (var property in settable)
            {
                object? before = property.GetValue(style);
                var thrown = Assert.Throws<TargetInvocationException>(() => property.SetValue(style, ValueFor(property.PropertyType))).InnerException;
                True(thrown is InvalidOperationException && thrown.Message.Contains("cannot be changed", StringComparison.Ordinal),
                    $"Setting {property.Name} of the shared style {style.Name} threw {thrown?.GetType().Name}: {thrown?.Message}");
                Equal(before, property.GetValue(style), $"{property.Name} of the shared style {style.Name}, after the attempt");
            }

        // The tab stops are a list, which cannot refuse an item; the list is not handed out.
        foreach (var style in shared)
        {
            Assert.Throws<InvalidOperationException>(() => style.TabStops.Add(new TabStop(100)));
            Assert.Throws<InvalidOperationException>(() => style.ClearTabStops());
            Assert.Throws<InvalidOperationException>(() => style.BasedOn = shared.Heading2);
            Equal(0, style.TabStopsToRead.Count, $"tab stops of {style.Name}");
            True(!style.TabStopsCleared, $"{style.Name} has not had its tab stops cleared");
        }
        Assert.Throws<InvalidOperationException>(() => shared.Add("Mine"));
        Equal(7, shared.Count, "styles of the shared collection");
        Equal(6.0, new Paragraph("Loose").SpaceAfter, "the space after a loose paragraph, after");
        Equal(20.0, shared.Heading1.FontSize, "the size of the shared heading style");

        // The message says what to do instead.
        string message = Assert.Throws<InvalidOperationException>(() => shared.Normal.SpaceAfter = 99).Message;
        True(message.Contains("document.Styles", StringComparison.Ordinal), "the message points at a document's own styles: " + message);

        // A document's own styles start from the same values and can be changed.
        var doc = new Document();
        doc.Styles.Normal.SpaceAfter = 99;
        doc.Styles.Heading1.TabStops.Add(new TabStop(100));
        doc.Styles.Add("Mine").Bold = true;
        Equal(99.0, doc.Styles.Normal.SpaceAfter, "a document's own base style");
        Equal(8, doc.Styles.Count, "a document's own styles");
        Equal(20.0, new Document().Styles.Heading1.FontSize, "a new document's heading style");
    }

    // ---- the waits between tries of a rename --------------------------------------------------------

    [Fact]
    public static void TheWaitsBetweenTriesOfARenameCannotBeWritten()
    {
        // Every save to a path in the process reads them. An array could be written into, by a test for one.
        var member = Assert.Single(typeof(PdfDocument).GetMember(nameof(PdfDocument.PlacementWaits), BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic));
        var property = member as PropertyInfo;
        True(property is { SetMethod: null } && property.PropertyType == typeof(ReadOnlySpan<int>),
            $"PlacementWaits is a {member.MemberType} of type {(member as FieldInfo)?.FieldType ?? property?.PropertyType}; it should be a read-only span that nothing can write");
        Equal(10, PdfDocument.PlacementWaits.Length, "waits");
    }

    // ---- comparing text ----------------------------------------------------------------------------

    /// <summary>
    /// The methods of <see cref="string"/> that compare by the rules of the current culture. Under some cultures
    /// they find two texts equal that are not, or one text the start of another where it is not.
    /// </summary>
    private static readonly string[] ByCulture =
    {
        "Boolean StartsWith(System.String)", "Boolean EndsWith(System.String)",
        "Int32 IndexOf(System.String)", "Int32 IndexOf(System.String, Int32)", "Int32 IndexOf(System.String, Int32, Int32)",
        "Int32 LastIndexOf(System.String)", "Int32 LastIndexOf(System.String, Int32)", "Int32 LastIndexOf(System.String, Int32, Int32)",
        "Int32 Compare(System.String, System.String)", "Int32 Compare(System.String, System.String, Boolean)",
        "Int32 CompareTo(System.String)", "Int32 CompareTo(System.Object)", "System.String ToLower()", "System.String ToUpper()",
    };

    /// <summary>Every operation code by its value, to step through the instructions of a method.</summary>
    private static readonly Dictionary<short, OpCode> OperationCodes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (OpCode)field.GetValue(null)!).ToDictionary(code => code.Value);

    /// <summary>The methods that the body of a method calls, read from its instructions.</summary>
    private static IEnumerable<MethodBase> Called(MethodBase method)
    {
        byte[]? body = method.GetMethodBody()?.GetILAsByteArray();
        if (body is null) yield break;
        Type[]? typeArguments = method.DeclaringType is { IsGenericType: true } type ? type.GetGenericArguments() : null;
        Type[]? methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;
        for (int at = 0; at < body.Length;)
        {
            short value = body[at] == 0xFE ? (short)(0xFE00 | body[at + 1]) : body[at];
            at += body[at] == 0xFE ? 2 : 1;
            var code = OperationCodes[value];
            int operand = code.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(body, at),
                _ => 4,
            };
            if (code.OperandType == OperandType.InlineMethod)
                yield return method.Module.ResolveMethod(BitConverter.ToInt32(body, at), typeArguments, methodArguments)!;
            at += operand;
        }
    }

    [Fact]
    public static void TextIsComparedTheSameWayUnderEveryCulture()
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var found = new List<string>();
        int methods = 0;
        foreach (var type in Library.GetTypes())
            foreach (var method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
            {
                methods++;
                foreach (var called in Called(method))
                    if (called.DeclaringType == typeof(string) && ByCulture.Contains(called.ToString()))
                        found.Add($"{type.FullName}.{method.Name} calls string.{called}");
            }
        True(methods > 1000, $"the methods of the library were read: {methods}");
        True(found.Count == 0, "These compare text by the rules of the current culture; give them StringComparison.Ordinal:\n" + string.Join("\n", found.Distinct()));
    }

    [Fact]
    public static void TheStandardFontsAreNamedForWordProcessorsWhateverTheCulture()
    {
        var cultures = new[] { "", "tr-TR", "de-DE", "ar-SA", "hu-HU", "th-TH" };
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            foreach (string culture in cultures)
            {
                System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
                Equal("Arial", PdfFontFace.HelveticaBoldOblique.FamilyName, "under " + culture);
                Equal("Times New Roman", PdfFontFace.TimesItalic.FamilyName, "under " + culture);
                Equal("Courier New", PdfFontFace.Courier.FamilyName, "under " + culture);
            }
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }

    // ---- what the library keeps for the whole process ------------------------------------------------

    /// <summary>
    /// The static fields that hold something that can change, and why each is allowed. An entry names a field as
    /// type and name; a star stands for any text. Each must still be found, so the list does not keep old names.
    /// </summary>
    private static readonly (string Field, string Why)[] Allowed =
    {
        ("*+<>c.<>9__*", "The compiler's cache of a lambda's delegate: made on first use, always the same delegate."),
        ("*+<>O.*", "The compiler's cache of a method group's delegate: made on first use, always the same delegate."),
        ("NuxPdf.PdfFontFamily.BundledArimo", "The built-in Arimo, read from its files on first use and never changed."),
        ("NuxPdf.PdfFontFamily.BundledTinos", "The built-in Tinos, read from its files on first use and never changed."),
        ("NuxPdf.PdfFontFamily.BundledCousine", "The built-in Cousine, read from its files on first use and never changed."),
        ("NuxPdf.PdfFontCollection.BuiltInFaceFamilies", "One-face families of the built-in fonts, each made once on first use and never changed."),
        ("NuxPdf.Fonts.StandardFontFace.Cache", "The standard faces, each made once on first use and never changed."),
        ("NuxPdf.PdfFontCollection.BuiltInFamilies", "A table of the built-in family names, filled when the class loads and only read after."),
        ("NuxPdf.PdfFontCollection.BuiltInFaces", "A table of the built-in face names, filled when the class loads and only read after."),
        ("NuxPdf.PdfFormField.LatinGlyphs", "A table of glyph names, filled when the class loads and only read after."),
        ("NuxPdf.Decryptor.Resolved", "A table of the keys of an encryption dictionary, filled when the class loads and only read after."),
        ("NuxPdf.SaslPrep+Table.*", "The tables that a password is spelled by, unpacked once by the first password that is not plain ASCII, and only read after."),
        ("NuxPdf.Reading.PageLines.Accents", "A table of the accents and what they are on a letter, filled when the class loads and only read after."),
        ("NuxPdf.Reading.GlyphCollection.All", "The five tables of glyph numbers, each unpacked once by the first file that needs it and never changed."),
        ("NuxPdf.Reading.ReadingTables.Table", "The table of glyph names, unpacked once by the first file that needs it and never changed."),
        ("NuxPdf.Layout.ParagraphStyleCollection.Default", "Fixed: every change throws (TheStylesOfAParagraphOutsideADocumentCannotBeChanged)."),
        ("NuxPdf.Layout.LanguageFit.Lacking", "Whether .NET has its data about languages: asked once for the process, and the same as long as it runs."),
        ("NuxPdf.OwnWords.TakesUnchecked", "Only tests set it, each for its own thread, to see the lists of words that nobody has checked. It goes when they are checked."),
        ("NuxPdf.Layout.ParagraphStyleCollection.NoBorders", "A private marker that is compared by reference, never changed and never handed out."),
    };

    /// <summary>
    /// Why a static field can hold something that changes, or null when it cannot. A constant cannot; neither
    /// can a read-only field of a type whose objects do not change. What is found is: a field that can be
    /// assigned, a field kept per thread or per asynchronous flow, and a read-only field that holds a value made
    /// later (<see cref="Lazy{T}"/>), a collection that can be added to, an array of slots that start empty,
    /// or an object of the library that has something to set or add. An array of values that are all there
    /// from the start is a table and is not looked at: write to none.
    /// </summary>
    private static string? Changeable(FieldInfo field)
    {
        if (field.IsLiteral) return null;
        var type = field.FieldType;
        if (field.IsDefined(typeof(ThreadStaticAttribute))) return "is kept per thread ([ThreadStatic])";
        if (type.IsGenericType && type.GetGenericTypeDefinition() is var open && (open == typeof(ThreadLocal<>) || open == typeof(AsyncLocal<>)))
            return $"is kept per thread or per asynchronous flow ({type.Name})";
        if (!field.IsInitOnly) return "can be assigned";
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Lazy<>)) return "holds a value made on first use";
        if (!type.IsInterface && type.Namespace is "System.Collections.Generic" or "System.Collections.Concurrent") return $"is a collection that can be added to ({type.Name})";
        if (type.IsArray && new NullabilityInfoContext().Create(field).ElementType?.ReadState == NullabilityState.Nullable) return "is an array of slots that start empty";
        if (type.Assembly == Library && type.IsClass && (WritableMembers(type).Count > 0 || type.GetMethods().Any(method => method.Name == "Add")))
            return $"is a {type.Name}, which can be changed";
        return null;
    }

    private static bool IsAllowed(string name, string pattern) => Regex.IsMatch(name, "^" + Regex.Escape(pattern).Replace(@"\*", ".*") + "$");

    [Fact]
    public static void NothingStaticCanChangeExceptWhatIsListed()
    {
        const BindingFlags statics = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var found = new List<string>();
        var used = new HashSet<string>();
        int fields = 0;
        foreach (var type in Library.GetTypes())
        {
            foreach (var ev in type.GetEvents(statics)) found.Add($"{type.FullName}.{ev.Name} is a static event");
            foreach (var field in type.GetFields(statics))
            {
                fields++;
                if (Changeable(field) is not { } why) continue;
                string name = $"{type.FullName}.{field.Name}";
                var entry = Allowed.FirstOrDefault(allowed => IsAllowed(name, allowed.Field));
                if (entry.Field is null) found.Add($"{name} {why}");
                else used.Add(entry.Field);
            }
        }
        True(fields > 100, $"the static fields of the library were read: {fields}");
        True(found.Count == 0,
            "These static fields hold something that every document of the process shares and that can change. Make each one read-only and " +
            "unchangeable, or, for built-in data that is loaded once, add it to Allowed with the reason it is safe:\n" + string.Join("\n", found));
        var stale = Allowed.Select(allowed => allowed.Field).Where(field => !used.Contains(field)).ToList();
        True(stale.Count == 0, "These entries of Allowed match nothing that can change any more; take them out: " + string.Join(", ", stale));
        True(Allowed.All(allowed => allowed.Why.Length > 20), "every entry says why");
    }

    [Fact]
    public static void TheCheckFindsWhatItLooksFor()
    {
        // The rule itself, on fields of this class made for it.
        string? Of(string name) => Changeable(typeof(Samples).GetField(name, BindingFlags.NonPublic | BindingFlags.Static)!);
        Equal("can be assigned", Of(nameof(Samples.Counter)));
        Equal("is kept per thread ([ThreadStatic])", Of(nameof(Samples.PerThread)));
        True(Of(nameof(Samples.PerFlow))!.StartsWith("is kept per thread or per asynchronous flow", StringComparison.Ordinal), "AsyncLocal");
        Equal("holds a value made on first use", Of(nameof(Samples.Later)));
        True(Of(nameof(Samples.Names))!.StartsWith("is a collection", StringComparison.Ordinal), "a dictionary");
        Equal("is an array of slots that start empty", Of(nameof(Samples.Slots)));
        Equal("is a TextStyle, which can be changed", Of(nameof(Samples.Style)));
        Equal(null, Of(nameof(Samples.Table)));
        Equal(null, Of(nameof(Samples.Color)));
        Equal(null, Of(nameof(Samples.Family)));
        True(IsAllowed("NuxPdf.Layout.Paragraph+<>c.<>9__12_0", "*+<>c.<>9__*") && !IsAllowed("NuxPdf.Layout.Paragraph.Cache", "*+<>c.<>9__*"), "a pattern");
    }

#pragma warning disable CS0169, CS0649 // Never used: they are only looked at.
    private static class Samples
    {
        internal static int Counter;
        [ThreadStatic] internal static int PerThread;
        internal static readonly AsyncLocal<int> PerFlow = new();
        internal static readonly Lazy<int> Later = new(() => 1);
        internal static readonly Dictionary<string, int> Names = new();
        internal static readonly PdfFontFamily?[] Slots = new PdfFontFamily?[4];
        internal static readonly TextStyle Style = new();
        internal static readonly string[] Table = { "a" };
        internal static readonly PdfColor Color = PdfColor.Red;
        internal static readonly PdfFontFamily Family = PdfFontFamily.Courier;
    }
#pragma warning restore CS0169, CS0649
}
