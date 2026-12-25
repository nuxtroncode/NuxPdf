using System.Reflection;
using NuxPdf;
using Xunit;
using static TestSupport;

/// <summary>
/// A document can stand in a using statement, which does nothing to it: it holds only memory. See
/// <see cref="PdfDocument.Dispose"/>.
/// </summary>
public static class DisposeTests
{
    private static readonly PdfFont Font = new(PdfFontFamily.Arimo.Regular, 12);

    private static byte[] OnePage(string text)
    {
        using var pdf = new PdfDocument { CompressObjects = false };
        pdf.AddPage().Graphics.DrawString(text, Font, PdfColor.Black, 72, 100);
        return pdf.ToArray();
    }

    [Fact]
    public static void PagesOfADisposedDocumentAreSavedWithTheOneTheyWereImportedInto()
    {
        var target = new PdfDocument();
        foreach (string text in new[] { "First", "Second" })
        {
            using var source = PdfDocument.Open(OnePage(text));
            target.ImportPages(source);
        }
        // Copying is finished when the target is saved, and by then both sources were disposed.
        var saved = RoundTrip(target);
        Equal("First, Second", string.Join(", ", saved.Pages.Select(page => PageContent.Of(page).Texts.Single().Value)), "the text of the imported pages;");
    }

    [Fact]
    public static void ADisposedDocumentWorksAsBeforeAndDisposingItTwiceIsHarmless()
    {
        var pdf = PdfDocument.Open(OnePage("Before"));
        var graphics = pdf.Pages[0].Graphics;
        pdf.Dispose();
        pdf.Dispose();
        graphics.DrawString("After", Font, PdfColor.Black, 72, 120);
        pdf.AddPage();
        var saved = RoundTrip(pdf);
        Equal(2, saved.Pages.Count, "pages;");
        Equal("Before, After", string.Join(", ", PageContent.Of(saved.Pages[0]).Texts.Select(text => text.Value)), "text drawn before and after;");
    }

    [Fact]
    public static void TheFileIsNotHeldOpenByADocumentThatIsNotDisposed()
    {
        string folder = Directory.CreateTempSubdirectory("nuxpdf-dispose-").FullName;
        try
        {
            string file = Path.Combine(folder, "a.pdf");
            File.WriteAllBytes(file, OnePage("Text"));
            var pdf = PdfDocument.Open(file);
            // Opened for this program alone, which fails on Windows while anything else has the file open.
            using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            File.Delete(file);
            Equal("Text", PageContent.Of(RoundTrip(pdf).Pages[0]).Texts.Single().Value, "read after the file is gone;");
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public static void ADocumentHasNoFinalizer()
    {
        // One would keep every document in memory for longer, and there is nothing for it to do.
        True(typeof(PdfDocument).GetMethod("Finalize", BindingFlags.Instance | BindingFlags.NonPublic)!.DeclaringType == typeof(object), "PdfDocument has no finalizer");
    }
}
