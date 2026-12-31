using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// The low-level objects of a PDF can change in any version. A program that uses one is told so by the compiler, with
/// NUXPDF001, and a program that uses only the rest of NuxPdf is told nothing.
/// </summary>
public static class LowLevelObjectTests
{
    private const string Id = "NUXPDF001";
    private const BindingFlags Own = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static bool IsLowLevel(Type type) => type.HasElementType ? IsLowLevel(type.GetElementType()!)
        : type.Namespace == typeof(PdfObject).Namespace || type.IsGenericType && type.GetGenericArguments().Any(IsLowLevel);

    private static bool IsMarked(MemberInfo member) => member.GetCustomAttribute<ExperimentalAttribute>() is { DiagnosticId: Id };

    private static IEnumerable<Type> TypesIn(MemberInfo member) => member switch
    {
        PropertyInfo property => [property.PropertyType, .. property.GetIndexParameters().Select(parameter => parameter.ParameterType)],
        FieldInfo field => [field.FieldType],
        MethodInfo method => [method.ReturnType, .. method.GetParameters().Select(parameter => parameter.ParameterType)],
        ConstructorInfo made => made.GetParameters().Select(parameter => parameter.ParameterType),
        _ => [],
    };

    [Fact]
    public static void EveryLowLevelTypeAndEveryMemberThatGivesOneIsMarkedAndNothingElse()
    {
        var types = typeof(PdfDocument).Assembly.GetExportedTypes();
        var low = types.Where(IsLowLevel).ToList();
        True(low.Count >= 10, $"the low-level types are found: {low.Count}");
        Equal("", string.Join(", ", low.Where(type => !IsMarked(type)).Select(type => type.Name)), "low-level types without the mark;");
        Equal("", string.Join(", ", types.Except(low).Where(IsMarked).Select(type => type.Name)), "other types with the mark;");

        // The compiler looks at the member that is used and not at its type, so "var trailer = pdf.Trailer;"
        // is noticed only when the property has the mark itself.
        var members = types.Except(low).SelectMany(type => type.GetMembers(Own)).Where(member => member is not MethodInfo { IsSpecialName: true }).ToList();
        string Names(IEnumerable<MemberInfo> some) => string.Join(", ", some.Select(member => $"{member.DeclaringType!.Name}.{member.Name}").Order(StringComparer.Ordinal));
        const string expected = "PdfDocument.Catalog, PdfDocument.Trailer, PdfFormField.Dictionary, PdfOutlineItem.Dictionary, PdfPage.Dictionary, PdfStructureElement.Attributes";
        Equal(expected, Names(members.Where(member => TypesIn(member).Any(IsLowLevel))), "members that give or take a low-level object;");
        Equal(expected, Names(members.Where(IsMarked)), "members with the mark;");
    }

    /// <summary>
    /// The samples are compiled with the library as a program is. Only those that need the
    /// objects of a file turn the error off, each in its own file, so all others show that NuxPdf is used without
    /// meeting it.
    /// </summary>
    [Fact]
    public static void OnlyTheSamplesThatLookIntoAFileTurnTheErrorOff()
    {
        string samples = Path.Combine(GuideSamples.RepositoryRoot, "samples");
        string Name(string file) => Path.GetRelativePath(samples, file).Replace('\\', '/');
        var files = Directory.GetFiles(samples, "*.*", SearchOption.AllDirectories)
            .Where(file => Path.GetExtension(file) is ".cs" or ".csproj" or ".props" && !Name(file).Split('/').Any(part => part is "bin" or "obj")).ToList();
        True(files.Count > 15, $"the samples are found: {files.Count}");
        Equal("Docs/CleanFileSamples.cs, Docs/FieldPlaceSamples.cs, Docs/TaggedFileSamples.cs, Docs/UploadSamples.cs, Reference/UploadPackage.cs",
            string.Join(", ", files.Where(file => Regex.IsMatch(File.ReadAllText(file), Id)).Select(Name).Order(StringComparer.Ordinal)), $"files that name {Id};");
    }

    /// <summary>A double holds whole numbers to 2 to the power of 53. The file that is saved has every digit of a larger one too.</summary>
    [Theory, InlineData(9007199254740993), InlineData(-9007199254740993), InlineData(1234567890123456789), InlineData(long.MaxValue - 1), InlineData(long.MinValue + 1), InlineData(long.MinValue), InlineData(0), InlineData(-7)]
    public static void AWholeNumberKeepsEveryDigitWhenTheFileIsOpenedAndSaved(long number)
    {
        Equal(number, new PdfNumber(number).AsLong, "the number itself;");
        Assert.Equal((double)number, new PdfNumber(number).Value);
        var made = new PdfDocument();
        made.AddPage();
        made.Catalog.Set("Large", number);
        for (int save = 0; save < 2; save++) made = PdfDocument.Open(made.ToArray());
        var read = Assert.IsType<PdfNumber>(made.Catalog["Large"]);
        Assert.True(read.IsInteger);
        Equal(number, read.AsLong, "after two saves;");
    }

    [Fact]
    public static void ANumberMadeFromADoubleIsRoundedAsBefore()
    {
        Assert.Equal((2, 4, -2), (new PdfNumber(2.5).AsLong, new PdfNumber(3.5).AsLong, new PdfNumber(-2.5).AsLong));
        Assert.Equal(0.1, new PdfNumber(0.1).Value);
        Assert.True(double.IsNaN(new PdfNumber(double.NaN).Value));
        Assert.False(new PdfNumber(5.0).IsInteger);
    }
}
