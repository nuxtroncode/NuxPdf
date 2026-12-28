using System.Reflection;

namespace NuxPdf.Signing;

/// <summary>
/// This package uses what NuxPdf keeps internal, so it works only with the NuxPdf of its own version. NuGet gives a warning
/// and no more where a project names another version, and the program would then stop at a member that is missing.
/// </summary>
internal static class SameVersion
{
    private static readonly string? Wrong = WhatIsWrong(Of(typeof(PdfDocument).Assembly), Of(typeof(SameVersion).Assembly));

    /// <exception cref="InvalidOperationException">NuxPdf has another version than this package.</exception>
    public static void Require()
    {
        if (Wrong is not null) throw new InvalidOperationException(Wrong);
    }

    public static string? WhatIsWrong(string? core, string? signing) => core is null || signing is null || core == signing ? null
        : $"The program has NuxPdf {core} and NuxPdf.Signing {signing}. They work only in the same version: give both packages the same one in the project.";

    /// <summary>The version of the package, without the commit that follows it.</summary>
    public static string? Of(Assembly assembly) => assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0];
}
