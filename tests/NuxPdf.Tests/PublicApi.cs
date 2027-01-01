using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;

/// <summary>
/// Writes down everything of an assembly that a program can use: one line for each type, member and enum value, which
/// says all that a program could depend on. A line stands on its own, so that lines can be sorted and merged.
/// </summary>
internal static class PublicApi
{
    private const BindingFlags Own = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    /// <summary>The lines of an assembly, sorted.</summary>
    public static List<string> Of(Assembly assembly) => Of(assembly.GetExportedTypes());

    /// <summary>The lines of some types, sorted.</summary>
    public static List<string> Of(IEnumerable<Type> types) => types.SelectMany(LinesOf).Order(StringComparer.Ordinal).ToList();

    private static IEnumerable<string> LinesOf(Type type)
    {
        // An extension block of C# 14 is two nested types of the compiler's, <G>$... with the members, and in it <M>$... with a method that takes what is
        // extended. A program writes the members after the name of that, so they stand here under it, with the package that adds them.
        if (type.Name.StartsWith('<'))
        {
            if (type.GetNestedTypes(Own).FirstOrDefault(one => one.Name.StartsWith("<M>", StringComparison.Ordinal)) is not { } block) yield break;
            string extended = Name(block.GetMethod("<Extension>$", Own)!.GetParameters()[0].ParameterType, full: true);
            foreach (string line in MembersOf(type, extended)) yield return $"{line}, added by {type.Assembly.GetName().Name}";
            yield break;
        }
        string name = Name(type.IsGenericTypeDefinition ? type.MakeGenericType(type.GetGenericArguments()) : type, full: true);
        yield return $"{name}: {Kind(type)}{Above(type)}{Limits(type.GetGenericArguments())}, in {type.Assembly.GetName().Name}{Marks(type)}";
        if (type.IsEnum)
        {
            foreach (string value in Enum.GetNames(type)) yield return $"{name}.{value} = {Convert.ToInt64(Enum.Parse(type, value), CultureInfo.InvariantCulture)}{Marks(type.GetField(value)!)}";
            yield break;
        }
        foreach (string line in MembersOf(type, name)) yield return line;
    }

    private static IEnumerable<string> MembersOf(Type type, string name)
    {
        foreach (var made in type.GetConstructors(Own).Where(Seen)) yield return $"{name}.new({Parameters(made)}){Reach(made)}{Marks(made)}";
        foreach (var field in type.GetFields(Own).Where(f => f.IsPublic || f.IsFamily || f.IsFamilyOrAssembly))
            yield return $"{name}.{field.Name}: {(field.IsLiteral ? "const " : (field.IsStatic ? "static " : "") + (field.IsInitOnly ? "readonly " : ""))}{Name(field.FieldType, new NullabilityInfoContext().Create(field))}"
                + (field.IsLiteral ? " = " + Value(field.GetRawConstantValue()) : "") + Marks(field);
        foreach (var property in type.GetProperties(Own))
        {
            MethodInfo? get = Seen(property.GetMethod) ? property.GetMethod : null, set = Seen(property.SetMethod) ? property.SetMethod : null;
            if ((get ?? set) is not { } either) continue;
            string index = property.GetIndexParameters() is { Length: > 0 } at ? $"[{Parameters(at)}]" : "";
            bool init = set?.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit)) == true;
            yield return $"{name}.{property.Name}{index}: {Kind(either)}{(property.IsDefined(typeof(RequiredMemberAttribute)) ? "required " : "")}{Name(property.PropertyType, new NullabilityInfoContext().Create(property))}"
                + $" {{{(get is null ? "" : $" get{Reach(get)};")}{(set is null ? "" : $" {(init ? "init" : "set")}{Reach(set)};")} }}{Marks(property)}";
        }
        foreach (var happening in type.GetEvents(Own).Where(e => Seen(e.AddMethod)))
            yield return $"{name}.{happening.Name}: {Kind(happening.AddMethod!)}event {Name(happening.EventHandlerType!, new NullabilityInfoContext().Create(happening))}{Reach(happening.AddMethod!)}{Marks(happening)}";
        var accessors = type.GetProperties(Own).SelectMany(p => p.GetAccessors(true)).Concat(type.GetEvents(Own).SelectMany(e => new[] { e.AddMethod, e.RemoveMethod })).ToHashSet();
        foreach (var method in type.GetMethods(Own).Where(m => Seen(m) && !accessors.Contains(m) && !m.Name.StartsWith('<')))
        {
            var generic = method.GetGenericArguments();
            yield return $"{name}.{method.Name}{(generic.Length > 0 ? $"<{string.Join(", ", generic.Select(g => g.Name))}>" : "")}({Parameters(method)}): "
                + $"{Kind(method)}{Name(method.ReturnType, new NullabilityInfoContext().Create(method.ReturnParameter))}{Limits(generic)}{Reach(method)}{Marks(method)}";
        }
    }

    private static bool Seen(MethodBase? method) => method is not null && (method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly);

    private static string Reach(MethodBase method) => method.IsPublic ? "" : " (protected)";

    /// <summary>
    /// What a program is told when it uses a name: that it can change in any version, or that it will go. A mark on a type holds for
    /// its members too, whose lines say so themselves.
    /// </summary>
    private static string Marks(MemberInfo member)
    {
        var marks = new List<string>();
        for (var one = member; one is not null; one = one.DeclaringType)
        {
            if (one.GetCustomAttribute<ExperimentalAttribute>(inherit: false) is { } experimental) marks.Add($"Experimental {experimental.DiagnosticId}");
            if (one.GetCustomAttribute<ObsoleteAttribute>(inherit: false) is { } obsolete) marks.Add(obsolete.IsError ? "Obsolete, an error" : "Obsolete");
        }
        return string.Concat(marks.Distinct().Select(mark => $" [{mark}]"));
    }

    private static string Kind(Type type)
    {
        if (type.IsEnum) return (type.IsDefined(typeof(FlagsAttribute)) ? "flags " : "") + "enum of " + Name(Enum.GetUnderlyingType(type));
        if (type.IsInterface) return "interface";
        if (typeof(Delegate).IsAssignableFrom(type)) return $"delegate {Name(type.GetMethod("Invoke")!.ReturnType)}({Parameters(type.GetMethod("Invoke")!)})";
        if (type.IsValueType) return (type.IsDefined(typeof(IsReadOnlyAttribute)) ? "readonly " : "") + (type.IsByRefLike ? "ref " : "") + "struct";
        return type.IsAbstract && type.IsSealed ? "static class" : (type.IsAbstract ? "abstract " : type.IsSealed ? "sealed " : "") + (type.GetMethod("<Clone>$") is null ? "class" : "record");
    }

    /// <summary>What a type is based on, and the interfaces it has.</summary>
    private static string Above(Type type)
    {
        if (type.IsEnum || typeof(Delegate).IsAssignableFrom(type)) return "";
        var above = new List<string>();
        if (type.BaseType is { } based && based != typeof(object) && based != typeof(ValueType)) above.Add(Name(based));
        above.AddRange(type.GetInterfaces().Where(one => one.IsVisible).Select(one => Name(one)).Order(StringComparer.Ordinal));
        return above.Count > 0 ? " : " + string.Join(", ", above) : "";
    }

    private static string Kind(MethodInfo method) =>
        method.IsStatic ? "static " : method.DeclaringType!.IsInterface ? "" : method.IsAbstract ? "abstract " : !method.IsVirtual || method.IsFinal && method.GetBaseDefinition() == method ? ""
            : method.GetBaseDefinition() == method ? "virtual " : method.IsFinal ? "sealed override " : "override ";

    private static string Limits(Type[] generic) => string.Concat(generic.Where(g => g.IsGenericParameter).Select(g =>
    {
        var asked = g.GenericParameterAttributes;
        var limits = new List<string>();
        if (asked.HasFlag(GenericParameterAttributes.NotNullableValueTypeConstraint)) limits.Add("struct");
        else if (asked.HasFlag(GenericParameterAttributes.ReferenceTypeConstraint)) limits.Add("class");
        limits.AddRange(g.GetGenericParameterConstraints().Where(limit => limit != typeof(ValueType)).Select(limit => Name(limit)));
        if (asked.HasFlag(GenericParameterAttributes.DefaultConstructorConstraint) && limits is not ["struct", ..]) limits.Add("new()");
        return limits.Count > 0 ? $" where {g.Name} : {string.Join(", ", limits)}" : "";
    }));

    private static string Parameters(MethodBase method) =>
        (method.IsDefined(typeof(ExtensionAttribute)) ? "this " : "") + Parameters(method.GetParameters());

    private static string Parameters(ParameterInfo[] parameters) => string.Join(", ", parameters.Select(parameter =>
        (parameter.IsDefined(typeof(ParamArrayAttribute)) ? "params " : "")
        + (!parameter.ParameterType.IsByRef ? "" : parameter.IsOut ? "out " : parameter.IsIn ? "in " : "ref ")
        + Name(parameter.ParameterType, new NullabilityInfoContext().Create(parameter)) + " " + parameter.Name
        + (parameter.HasDefaultValue ? " = " + Default(parameter) : "")));

    private static string Default(ParameterInfo parameter)
    {
        var type = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;
        if (parameter.RawDefaultValue is not { } value) return type.IsValueType && type == parameter.ParameterType ? "default" : "null";
        return type.IsEnum && Enum.GetName(type, value) is { } named ? $"{Name(type)}.{named}" : Value(value);
    }

    private static string Value(object? value) => value switch
    {
        null => "null",
        string text => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n") + "\"",
        bool yes => yes ? "true" : "false",
        _ => Convert.ToString(value, CultureInfo.InvariantCulture)!,
    };

    /// <summary>A type as C# writes it. Types of the assembly keep their namespace only where they are described themselves.</summary>
    private static string Name(Type type, NullabilityInfo? nullable = null, bool full = false)
    {
        // Of a T without limits the compiler says that it may be null, whether the code has a question mark or not.
        string mark = !type.IsValueType && !type.IsGenericParameter && nullable is not null && (nullable.ReadState == NullabilityState.Nullable || nullable.WriteState == NullabilityState.Nullable) ? "?" : "";
        if (type.IsByRef) return Name(type.GetElementType()!, nullable);
        if (type.IsArray) return Name(type.GetElementType()!, nullable?.ElementType) + $"[{new string(',', type.GetArrayRank() - 1)}]" + mark;
        if (Nullable.GetUnderlyingType(type) is { } inner) return Name(inner) + "?";
        if (type.IsGenericParameter) return type.Name + mark;
        string name = Type.GetTypeCode(type) switch
        {
            _ when type.IsEnum => type.Name,
            TypeCode.String => "string", TypeCode.Boolean => "bool", TypeCode.Byte => "byte", TypeCode.SByte => "sbyte", TypeCode.Char => "char",
            TypeCode.Int16 => "short", TypeCode.UInt16 => "ushort", TypeCode.Int32 => "int", TypeCode.UInt32 => "uint", TypeCode.Int64 => "long", TypeCode.UInt64 => "ulong",
            TypeCode.Single => "float", TypeCode.Double => "double", TypeCode.Decimal => "decimal",
            _ => type == typeof(void) ? "void" : type == typeof(object) ? "object" : type.Name.Split('`')[0],
        };
        if (type.IsNested) name = Name(type.DeclaringType!, full: full) + "." + name;
        else if (full && type.Namespace is { Length: > 0 } space) name = space + "." + name;
        if (type.IsGenericType)
            name += $"<{string.Join(", ", type.GetGenericArguments().Select((one, i) => Name(one, nullable?.GenericTypeArguments.ElementAtOrDefault(i))))}>";
        return name + mark;
    }
}
