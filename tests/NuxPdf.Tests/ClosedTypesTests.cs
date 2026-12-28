using System.Reflection;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// No class of NuxPdf can be derived from outside the library. None was made for it, and what is open once cannot be
/// closed later without breaking programs; the other way round is possible at any time.
/// </summary>
public static class ClosedTypesTests
{
    private static bool SeenOutside(MethodBase made) => made.IsPublic || made.IsFamily || made.IsFamilyOrAssembly;

    /// <summary>One that a program made would belong to no document, and nothing takes it.</summary>
    [Fact]
    public static void WhatADocumentHasOneOfIsNotMadeByAProgram()
    {
        var made = new[] { typeof(PdfSecurity), typeof(PdfStructureTree) }.Where(type => type.GetConstructors().Length > 0).Select(type => type.Name).ToList();
        True(made.Count == 0, "public constructors: " + string.Join(", ", made));
        var pdf = new PdfDocument();
        True(pdf.Security != null && pdf.Structure != null, "a document has them");
    }

    [Fact]
    public static void NoClassCanBeDerivedFromOutsideTheLibrary()
    {
        const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var classes = typeof(PdfDocument).Assembly.GetExportedTypes().Where(type => type.IsClass).ToList();
        True(classes.Count > 40, $"the public classes are found: {classes.Count}");
        var open = classes.Where(type => !type.IsSealed && type.GetConstructors(All).Any(SeenOutside)).Select(type => type.FullName).ToList();
        // A program makes a Table with new, so its constructor is public, and Table<T> derives from it. It has nothing to override,
        // and a class of a program that derives from it is refused when one is made.
        True(open.Remove("NuxPdf.Layout.Table"), "Table is open");
        True(typeof(NuxPdf.Layout.Table).GetMethods(All | BindingFlags.DeclaredOnly).All(method => !method.IsVirtual), "a derived class finds nothing in Table to override");
        True(open.Count == 0, "Seal these, or make their constructors internal or private protected: " + string.Join(", ", open));
        // The classes that are not sealed, because NuxPdf derives from them itself.
        Equal("Block, BlockContainer, Chart, FormField, PdfException, PdfFontFace, PdfObject, Table",
            string.Join(", ", classes.Where(type => !type.IsSealed).Select(type => type.Name).Order(StringComparer.Ordinal)), "public classes that are not sealed;");
    }

    private sealed class OwnTable : NuxPdf.Layout.Table;

    [Fact]
    public static void AClassOfAProgramThatDerivesFromTableIsRefused()
    {
        string message = "";
        try { _ = new OwnTable(); } catch (NotSupportedException e) { message = e.Message; }
        True(message.Contains("OwnTable") && message.Contains("AddTable<T>(culture)"), "refused in words: " + message);
        // The library's own are not.
        _ = new NuxPdf.Layout.Table();
        _ = new NuxPdf.Layout.Document().AddSection().AddTable<int>(System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public static void NoPublicClassShowsAMemberOnlyForDerivedClasses()
    {
        const BindingFlags Own = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        // An override shows what its base shows, which is a class of .NET.
        var shown = typeof(PdfDocument).Assembly.GetExportedTypes().Where(type => type.IsClass)
            .SelectMany(type => type.GetMethods(Own).Where(method => (method.IsFamily || method.IsFamilyOrAssembly) && method.GetBaseDefinition() == method).Select(method => type.Name + "." + method.Name)
                .Concat(type.GetFields(Own).Where(field => field.IsFamily || field.IsFamilyOrAssembly).Select(field => type.Name + "." + field.Name))).ToList();
        True(shown.Count == 0, "protected members of public classes: " + string.Join(", ", shown));
    }

    [Fact]
    public static void WhatAProgramMakesItselfCanStillBeMade()
    {
        var section = new Document().AddSection();
        section.Add(new Paragraph());
        section.Add(new Spacer(10));
        Equal(2, section.Blocks.Count, "blocks that were made with new;");
        True(new PdfDictionary(new PdfDictionary { ["A"] = new PdfName("B") }).GetName("A") == "B", "a dictionary is made and copied");
    }

    /// <summary><c>style</c> is a named style, as in AddParagraph(text, style); how one piece of text looks is <c>textStyle</c>.</summary>
    [Fact]
    public static void EveryParameterThatTakesATextStyleHasTheSameName()
    {
        var texts = typeof(PdfDocument).Assembly.GetExportedTypes().SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => !method.IsSpecialName).SelectMany(method => method.GetParameters()).Where(one => one.ParameterType == typeof(TextStyle)).ToList();
        True(texts.Count >= 6, $"methods that take a TextStyle: {texts.Count}");
        // A record's Equals has a parameter of its own type too.
        var other = texts.Where(one => one.Member.Name != "Equals" && one.Name != "textStyle").Select(one => $"{one.Member.Name}({one.Name})").ToList();
        True(other.Count == 0, "a TextStyle under another name: " + string.Join(", ", other));
    }
}
