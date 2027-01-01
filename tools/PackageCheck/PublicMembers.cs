// What a program that uses an assembly can reach in it, under the names the compiler gives the
// members in the documentation file ("M:NuxPdf.PdfDocument.Open(System.String,System.String)").
// tools/PublicDescriptions, which writes the documentation file of the package, and the package
// check both take them from here. A name made wrongly here cannot go unseen: every name has to be
// in the file the compiler wrote, or the build stops.

using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Xml.Linq;

namespace NuxPdf.Tools;

/// <summary>The members of an assembly that a program can use, by their names in a documentation file.</summary>
/// <param name="Names">All of them.</param>
/// <param name="Described">Those that must have a description: not what the compiler made itself, and not an override, whose description is that of what it overrides.</param>
internal sealed record PublicMembers(IReadOnlySet<string> Names, IReadOnlySet<string> Described)
{
    private const BindingFlags Own = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    /// <summary>Reads an assembly. Nothing in it is run. The others are the assemblies it needs beside those of .NET.</summary>
    public static PublicMembers Of(byte[] assembly, params byte[][] others)
    {
        var context = new AssemblyLoadContext("read only", isCollectible: true);
        try
        {
            foreach (var other in others) context.LoadFromStream(new MemoryStream(other));
            return Of(context.LoadFromStream(new MemoryStream(assembly)).GetExportedTypes());
        }
        finally
        {
            context.Unload();
        }
    }

    /// <summary>The members of these types, which are public, and the types themselves.</summary>
    public static PublicMembers Of(IEnumerable<Type> types)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var described = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in types)
        {
            names.Add("T:" + Declared(type));
            // For an extension block of C# 14 the compiler makes two nested types of its own, <G>$... with the members and <M>$... in it. The members have
            // their descriptions there, and the types none.
            if (!type.Name.StartsWith('<')) described.Add("T:" + Declared(type));
            // Nobody names the methods the compiler gives a delegate.
            if (type.IsSubclassOf(typeof(MulticastDelegate))) continue;

            // A protected member is of use only to a class derived from this one, so only where one can be.
            var open = !type.IsSealed && type.GetConstructors(Own).Any(made => made.IsPublic || made.IsFamily || made.IsFamilyOrAssembly);
            bool Seen(MethodBase? method) => method != null && (method.IsPublic || (open && (method.IsFamily || method.IsFamilyOrAssembly)));

            foreach (var member in type.GetMembers(Own))
            {
                var (seen, name, made) = member switch
                {
                    FieldInfo field => (!field.IsSpecialName && (field.IsPublic || (open && (field.IsFamily || field.IsFamilyOrAssembly))), "F:" + Declared(type) + "." + field.Name, false),
                    PropertyInfo property => (Seen(property.GetMethod) || Seen(property.SetMethod),
                        "P:" + Declared(type) + "." + property.Name + Parameters(property.GetIndexParameters()), Overrides(property.GetMethod ?? property.SetMethod!)),
                    EventInfo happening => (Seen(happening.AddMethod), "E:" + Declared(type) + "." + happening.Name, Overrides(happening.AddMethod!)),
                    // The constructor without parameters is there also when nobody wrote it, and nothing in the assembly tells the two apart.
                    ConstructorInfo constructor => (Seen(constructor), "M:" + Declared(type) + ".#ctor" + Parameters(constructor.GetParameters()), constructor.GetParameters().Length == 0),
                    MethodInfo method => (Seen(method) && !IsAccessor(type, method), "M:" + Declared(type) + "." + method.Name
                        + (method.IsGenericMethodDefinition ? "``" + method.GetGenericArguments().Length : "") + Parameters(method.GetParameters())
                        + (method.Name is "op_Implicit" or "op_Explicit" ? "~" + Name(method.ReturnType) : ""), Overrides(method)),
                    _ => (false, "", false), // a nested type, which is among the types itself
                };
                if (!seen) continue;
                names.Add(name);
                if (!made && !member.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)) described.Add(name);
            }
        }
        return new PublicMembers(names, described);
    }

    /// <summary>
    /// What is wrong with a documentation file that a package is to hold, or null: every member that must have a
    /// description is in it, nothing is in it that a program cannot use, and no reference leads to such a thing.
    /// </summary>
    /// <param name="document">The documentation file.</param>
    /// <param name="own">What the names of the assembly's own classes start with: "NuxPdf.".</param>
    public string? WrongWith(XDocument document, string own)
    {
        var members = document.Descendants("member").Select(member => (string?)member.Attribute("name") ?? "").ToList();
        if (Listed(members.Where(name => !Names.Contains(name))) is { } hidden)
            return "describes what a program cannot use: " + hidden;
        if (Listed(Described.Except(members)) is { } missing)
            return "has no description of what a program can use: " + missing;
        if (Listed(members.GroupBy(name => name).Where(same => same.Count() > 1).Select(same => same.Key)) is { } twice)
            return "describes more than once: " + twice;
        if (Listed(from reference in document.Descendants().Attributes("cref")
            let to = reference.Value
            where to.Length < 2 || to[1] != ':' || to[0] == '!' || (to[2..].StartsWith(own, StringComparison.Ordinal) && !Names.Contains(to))
            select $"{to} in the description of {(string?)reference.Parent!.AncestorsAndSelf("member").FirstOrDefault()?.Attribute("name")}") is { } dangling)
            return "refers to what a program cannot use: " + dangling;
        return null;
    }

    private static string? Listed(IEnumerable<string> found)
    {
        var all = found.Order(StringComparer.Ordinal).ToList();
        return all.Count == 0 ? null : string.Join(", ", all.Take(20)) + (all.Count > 20 ? $" and {all.Count - 20} more" : "");
    }

    private static bool Overrides(MethodInfo method) => method.IsVirtual && !method.Attributes.HasFlag(MethodAttributes.NewSlot);

    // get_ and set_, add_ and remove_. An operator has a special name too, and is written by hand.
    private static bool IsAccessor(Type type, MethodInfo method) => method.IsSpecialName
        && (type.GetProperties(Own).Any(one => one.GetMethod == method || one.SetMethod == method) || type.GetEvents(Own).Any(one => one.AddMethod == method || one.RemoveMethod == method));

    private static string Parameters(ParameterInfo[] parameters) =>
        parameters.Length == 0 ? "" : "(" + string.Join(",", parameters.Select(parameter => Name(parameter.ParameterType))) + ")";

    /// <summary>The name of a class where it is used, in the parameters of a method: List{System.Int32}.</summary>
    private static string Name(Type type)
    {
        if (type.IsByRef) return Name(type.GetElementType()!) + "@";
        if (type.IsPointer) return Name(type.GetElementType()!) + "*";
        if (type.IsArray)
            return Name(type.GetElementType()!) + (type.GetArrayRank() == 1 ? "[]" : "[" + string.Join(",", Enumerable.Repeat("0:", type.GetArrayRank())) + "]");
        if (type.IsGenericParameter) return (type.DeclaringMethod != null ? "``" : "`") + type.GenericParameterPosition;
        // A nested class takes its arguments after those of the one around it.
        var arguments = type.GetGenericArguments();
        var around = type.DeclaringType;
        var before = around?.GetGenericArguments().Length ?? 0;
        var start = around == null ? Space(type) : Name(before == 0 ? around : around.MakeGenericType(arguments[..before])) + ".";
        return start + type.Name.Split('`')[0] + (arguments.Length == before ? "" : "{" + string.Join(",", arguments[before..].Select(Name)) + "}");
    }

    /// <summary>The name of a class where it is declared: List`1.</summary>
    private static string Declared(Type type) => (type.DeclaringType is { } around ? Declared(around) + "." : Space(type)) + type.Name;

    private static string Space(Type type) => type.Namespace is { } space ? space + "." : "";
}
