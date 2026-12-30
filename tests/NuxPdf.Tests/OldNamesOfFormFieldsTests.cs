using System.Reflection;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>NUXPDF-315: IsRequired and IsReadOnly of a new form field were called Required and ReadOnly. The old names work until version 1.0.0.</summary>
public static class OldNamesOfFormFieldsTests
{
#pragma warning disable CS0618 // The old names are what is tried here.
    [Fact]
    public static void TheOldNamesSetTheSameValues()
    {
        var old = new TextField("name") { Required = true, ReadOnly = true };
        Equal((true, true, true, true), (old.IsRequired, old.IsReadOnly, old.Required, old.ReadOnly), "in an object initializer");
        old.IsRequired = false;
        Equal((false, true), (old.Required, old.ReadOnly), "the old name reads what the new one set");
        old.IsReadOnly = false;
        True(!old.ReadOnly, "and the other");
        old.Required = true;

        var doc = new Document();
        doc.AddSection().Add(old);
        doc.Sections[0].AddTextField("place", "Place").ReadOnly = true;
        var form = PdfDocument.Open(doc.Render().ToArray()).Form;
        Equal((2, 1), (form["name"].Dictionary.GetInt("Ff"), form["place"].Dictionary.GetInt("Ff")), "in the file");
    }
#pragma warning restore CS0618

    /// <summary>The compiler warns and does not refuse, and it says what to write.</summary>
    [Theory]
    [InlineData("Required")]
    [InlineData("ReadOnly")]
    public static void TheCompilerNamesTheNewName(string old)
    {
        var mark = typeof(FormField).GetProperty(old)!.GetCustomAttribute<ObsoleteAttribute>()!;
        True(!mark.IsError && mark.Message!.Contains("Write Is" + old, StringComparison.Ordinal), mark.Message!);
        True(typeof(FormField).GetProperty("Is" + old)!.GetCustomAttribute<ObsoleteAttribute>() is null, "the new name has no mark");
    }
}
