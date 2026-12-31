using System.Reflection;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>NUXPDF-315: the Anchor of a paragraph was called Bookmark. The old names work until version 1.0.0.</summary>
public static class OldNameOfAnchorTests
{
#pragma warning disable CS0618 // The old names are what is tried here.
    [Fact]
    public static void TheOldNameSetsTheSameValue()
    {
        var old = new Paragraph("Appendix") { Bookmark = "appendix" };
        Equal(("appendix", "appendix"), (old.Anchor, old.Bookmark), "in an object initializer");
        old.Anchor = "end";
        Equal("end", old.Bookmark, "the old name reads what the new one set");
        old.Bookmark = null;
        True(old.Anchor is null, "null takes it away");
    }

    [Fact]
    public static void TheOldKindsOfWarningAreTheNewOnesAndAreWrittenWithTheNewName()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.AddParagraph().AddInternalLink("there", "nowhere");
        section.AddParagraph("One").Bookmark = "x";
        section.AddParagraph("Two").Anchor = "x";
        var pdf = doc.Render();
        Equal(1, doc.Warnings.Count(one => one.Kind == LayoutWarningKind.MissingBookmark));
        Equal(1, doc.Warnings.Count(one => one.Kind == LayoutWarningKind.DuplicateBookmark));
        Equal("DuplicateAnchor MissingAnchor", string.Join(' ', doc.Warnings.Select(one => one.Kind.ToString()).Order(StringComparer.Ordinal)));
        Equal(0, pdf.Outline.Items.Count, "an anchor is no bookmark of the viewer:");
    }
#pragma warning restore CS0618

    /// <summary>The compiler warns and does not refuse, and it says what to write.</summary>
    [Theory]
    [InlineData(typeof(Paragraph), "Bookmark", "Anchor")]
    [InlineData(typeof(LayoutWarningKind), "MissingBookmark", "MissingAnchor")]
    [InlineData(typeof(LayoutWarningKind), "DuplicateBookmark", "DuplicateAnchor")]
    public static void TheCompilerNamesTheNewName(Type type, string old, string name)
    {
        var mark = type.GetMember(old).Single().GetCustomAttribute<ObsoleteAttribute>()!;
        True(!mark.IsError && mark.Message!.Contains("now called " + name, StringComparison.Ordinal), mark.Message!);
        True(type.GetMember(name).Single().GetCustomAttribute<ObsoleteAttribute>() is null, "the new name has no mark");
    }
}
