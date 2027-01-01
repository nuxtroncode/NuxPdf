using System.Reflection;
using System.Xml.Linq;
using NuxPdf;
using NuxPdf.Tools;
using Xunit;
using static TestSupport;

/// <summary>
/// The documentation file that ships in the package describes what a program can use and nothing else. The build
/// writes it so (tools/PublicDescriptions), and the package check looks at it again; both take what a program can use
/// from tools/PackageCheck/PublicMembers.cs, which is tested here.
/// </summary>
public static class PublicDescriptionsTests
{
    private static XDocument Shipped() => XDocument.Load(Path.ChangeExtension(typeof(PdfDocument).Assembly.Location, ".xml"));

    /// <summary>Asked of the classes themselves, by name only, without the code that wrote the file.</summary>
    [Fact]
    public static void TheFileBesideTheAssemblyNamesOnlyWhatIsPublic()
    {
        var types = typeof(PdfDocument).Assembly.GetExportedTypes().ToDictionary(type => type.FullName!.Replace('+', '.'));
        var names = Shipped().Descendants("member").Select(member => (string)member.Attribute("name")!).ToList();
        True(names.Count > 500, $"descriptions are found: {names.Count}");
        var hidden = names.Where(name =>
        {
            string plain = name[2..].Split('(')[0];
            if (name[0] == 'T') return !types.ContainsKey(plain);
            int dot = plain.LastIndexOf('.');
            string member = plain[(dot + 1)..].Split('`')[0].Replace("#ctor", ".ctor");
            return !types.TryGetValue(plain[..dot], out var type) || type.GetMember(member, BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static).Length == 0;
        }).ToList();
        True(hidden.Count == 0, "described and not public: " + string.Join(", ", hidden));
        True(!names.Contains("P:NuxPdf.PdfFontFace.CapHeight"), "an internal property of a public class");
        True(names.Contains("M:NuxPdf.PdfDocument.Open(System.String,System.String)"), "a public method");
    }

    [Fact]
    public static void EveryShapeOfMemberHasTheNameTheCompilerGivesIt()
    {
        var members = PublicMembers.Of([typeof(Shapes<>), typeof(Shapes<>.Inner<>), typeof(Shapes<>.Call), typeof(Open), typeof(Shut)]);
        string[] described =
        [
            "E:PublicDescriptionsTests.Shapes`1.Happened",
            "F:PublicDescriptionsTests.Shapes`1.Field",
            "M:PublicDescriptionsTests.Open.#ctor(System.Int32)",
            "M:PublicDescriptionsTests.Open.ForDerived",
            "M:PublicDescriptionsTests.Open.ForDerivedOrOwn",
            "M:PublicDescriptionsTests.Shapes`1.#ctor(`0)",
            "M:PublicDescriptionsTests.Shapes`1.Arrays(System.Int32[],System.Int32[0:,0:],System.Int32[][])",
            "M:PublicDescriptionsTests.Shapes`1.Generic``2(``0,System.Collections.Generic.Dictionary{`0,System.Collections.Generic.List{``1}})",
            "M:PublicDescriptionsTests.Shapes`1.Nested(PublicDescriptionsTests.Shapes{System.Int32}.Inner{System.String},System.Collections.Generic.Dictionary{System.Int32,System.String}.Enumerator)",
            "M:PublicDescriptionsTests.Shapes`1.References(System.Int32@,System.String@,System.Nullable{System.Double})",
            "M:PublicDescriptionsTests.Shapes`1.op_Addition(PublicDescriptionsTests.Shapes{`0},PublicDescriptionsTests.Shapes{`0})",
            "M:PublicDescriptionsTests.Shapes`1.op_Implicit(PublicDescriptionsTests.Shapes{`0})~System.Int32",
            "P:PublicDescriptionsTests.Shapes`1.Item(System.Int32,System.String)",
            "P:PublicDescriptionsTests.Shapes`1.ReadOutside",
            "T:PublicDescriptionsTests.Open",
            "T:PublicDescriptionsTests.Shapes`1",
            "T:PublicDescriptionsTests.Shapes`1.Call",
            "T:PublicDescriptionsTests.Shapes`1.Inner`1",
            "T:PublicDescriptionsTests.Shut",
        ];
        Equal(string.Join("\n", described), string.Join("\n", members.Described.Order(StringComparer.Ordinal)), "what must have a description;");
        // There for a program, and without a description of its own: made by the compiler, or an override.
        Equal("M:PublicDescriptionsTests.Shapes`1.Inner`1.#ctor\nM:PublicDescriptionsTests.Shapes`1.ToString",
            string.Join("\n", members.Names.Except(members.Described).Order(StringComparer.Ordinal)), "what may have one;");
    }

    /// <summary>A property in an extension block of C# 14 must have a description, and the nested types that the compiler makes for the block have none.</summary>
    [Fact]
    public static void AnAddedPropertyMustHaveADescriptionAndWhatTheCompilerMakesForItNeedNot()
    {
        var members = PublicMembers.Of(typeof(GeorgianFontFamily).Assembly.GetExportedTypes());
        Assert.Collection(members.Described.Order(StringComparer.Ordinal), one => Equal("M:NuxPdf.GeorgianFontFamily.get_Georgian", one),
            one => Assert.Matches(@"^P:NuxPdf\.GeorgianFontFamily\.<G>\$[0-9A-F]+\.Georgian\z", one), one => Equal("T:NuxPdf.GeorgianFontFamily", one));
        Assert.Contains(members.Names, name => name.StartsWith("T:NuxPdf.GeorgianFontFamily.<G>$", StringComparison.Ordinal));
        Assert.Null(members.WrongWith(XDocument.Load(Path.ChangeExtension(typeof(GeorgianFontFamily).Assembly.Location, ".xml")), "NuxPdf.Georgian"));
    }

    [Fact]
    public static void AFileWithTooMuchTooLittleOrAReferenceThatLeadsNowhereIsRefused()
    {
        var members = PublicMembers.Of([typeof(Open)]);
        const string Own = "PublicDescriptionsTests.";
        XElement Member(string name, string? to = null) => new("member", new XAttribute("name", name), to == null ? null : new XElement("summary", new XElement("see", new XAttribute("cref", to))));
        XDocument File(params XElement[] more) => new(new XElement("doc", members.Described.Select(name => Member(name)), more));

        Assert.Null(members.WrongWith(File(), Own));
        Assert.Contains("cannot use: M:PublicDescriptionsTests.Open.Hidden", members.WrongWith(File(Member("M:PublicDescriptionsTests.Open.Hidden")), Own));
        Assert.Contains("more than once: T:PublicDescriptionsTests.Open", members.WrongWith(File(Member("T:PublicDescriptionsTests.Open")), Own));
        var less = File();
        less.Descendants("member").Single(member => (string)member.Attribute("name")! == "M:PublicDescriptionsTests.Open.ForDerived").Remove();
        Assert.Contains("no description of what a program can use: M:PublicDescriptionsTests.Open.ForDerived", members.WrongWith(less, Own));
        foreach (string to in new[] { "M:PublicDescriptionsTests.Open.Hidden", "!:Gone" })
        {
            var leading = File();
            leading.Descendants("member").First().Add(new XElement("see", new XAttribute("cref", to)));
            Assert.Contains("refers to what a program cannot use: " + to, members.WrongWith(leading, Own));
        }
        var outside = File();
        outside.Descendants("member").First().Add(new XElement("see", new XAttribute("cref", "T:System.String")));
        Assert.Null(members.WrongWith(outside, Own));
    }

    // The members are here for their names only.
#pragma warning disable CS0067, CS0649, CS0169, CA1822
    public class Shapes<T> where T : notnull
    {
        public int Field;
        internal int HiddenField;
        internal Shapes() { }
        public Shapes(T one) { }
        public event Action? Happened;
        public int ReadOutside { get; private set; }
        internal int HiddenProperty { get; set; }
        public int this[int at, string name] => at;
        public void Arrays(int[] one, int[,] two, int[][] three) { }
        public void References(ref int one, out string two, double? three) => two = "";
        public void Generic<TOne, TTwo>(TOne one, Dictionary<T, List<TTwo>> two) { }
        public void Nested(Shapes<int>.Inner<string> one, Dictionary<int, string>.Enumerator two) { }
        internal void Hidden() { }
        private void Private() { }
        public override string ToString() => "";
        public static Shapes<T> operator +(Shapes<T> one, Shapes<T> two) => one;
        public static implicit operator int(Shapes<T> one) => 0;
        public delegate void Call(T one);
        public sealed class Inner<TInner>;
    }

    public class Open
    {
        public Open(int one) { }
        protected void ForDerived() { }
        protected internal void ForDerivedOrOwn() { }
        private protected void ForOwnDerived() { }
        internal void Hidden() { }
    }

    /// <summary>Public, and no program can derive from it: its protected member is out of reach.</summary>
    public class Shut
    {
        private protected Shut() { }
        protected void OutOfReach() { }
    }
#pragma warning restore
}
