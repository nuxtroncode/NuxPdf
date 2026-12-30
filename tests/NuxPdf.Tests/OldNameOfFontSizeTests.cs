using System.Reflection;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>NUXPDF-310: FontSize of a text style and of a named style was called Size. The old name works until version 1.0.0.</summary>
public static class OldNameOfFontSizeTests
{
#pragma warning disable CS0618 // The old name is what is tried here.
    [Fact]
    public static void TheOldNameSetsTheSameValue()
    {
        var old = new TextStyle { Size = 14, Bold = true };
        Equal((14.0, 14.0), (old.FontSize, old.Size), "of a text style, in an object initializer");
        old.FontSize = 9;
        Equal(9.0, old.Size, "the old name reads what the new one set");
        old.Size = null;
        True(old.FontSize is null, "null through the old name inherits the size");

        var named = new Document().Styles.Add("Label");
        named.Size = 8;
        Equal((8.0, 8.0), (named.FontSize, named.Size), "of a named style");
        var doc = new Document();
        doc.Styles.Normal.Size = 10;
        Equal((10.0, 10.0), (doc.FontSize, doc.Styles.Normal.FontSize), "of the whole document");

        Throws<ArgumentOutOfRangeException>(() => old.Size = -1);
        Throws<ArgumentOutOfRangeException>(() => named.Size = double.NaN);
    }

    [Fact]
    public static void BothNamesMakeTheSameDocument()
    {
        Equal(Convert.ToHexString(Made(new TextStyle { FontSize = 17 }, style => style.FontSize = 23)), Convert.ToHexString(Made(new TextStyle { Size = 17 }, style => style.Size = 23)));

        static byte[] Made(TextStyle text, Action<ParagraphStyle> setHeading)
        {
            var doc = new Document();
            setHeading(doc.Styles.Heading1);
            var section = doc.AddSection();
            section.AddHeading("Large");
            section.AddParagraph().AddText("Some words", text).AddText(" and others");
            var pdf = doc.Render();
            pdf.Reproducible = true;
            return pdf.ToArray();
        }
    }
#pragma warning restore CS0618

    /// <summary>The compiler warns and does not refuse, and it says what to write.</summary>
    [Theory]
    [InlineData(typeof(TextStyle))]
    [InlineData(typeof(ParagraphStyle))]
    public static void TheCompilerNamesTheNewName(Type style)
    {
        var mark = style.GetProperty("Size")!.GetCustomAttribute<ObsoleteAttribute>()!;
        True(!mark.IsError && mark.Message!.Contains("Write FontSize", StringComparison.Ordinal), mark.Message!);
        True(style.GetProperty("FontSize")!.GetCustomAttribute<ObsoleteAttribute>() is null, "the new name has no mark");
    }
}
