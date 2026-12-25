using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;

/// <summary>
/// The five reference documents of samples/Reference that are laid out as one document (the two merged files are
/// in <see cref="ReferenceMergedFileTests"/>), as the tests look at them: built once, saved with fixed
/// dates, and read back from the saved bytes. They are documents of the kinds that applications make with a
/// document model: sheets of labels, a report, a page to sign, a fixed-width listing and a filled-in form.
/// </summary>
internal static class ReferenceDocuments
{
    public const string Labels = "mailing-labels";
    public const string Report = "directory-report";
    public const string Signatures = "signature-page";
    public const string Listing = "score-listing";
    public const string Form = "filled-form";

    /// <summary>The names of the five documents, for a theory that is about each of them.</summary>
    public static readonly TheoryData<string> Names = new() { Labels, Report, Signatures, Listing, Form };

    /// <summary>US Letter, in points.</summary>
    public const double LetterWidth = 612, LetterHeight = 792;

    /// <summary>The date that every reference document is given as its creation and modification date.</summary>
    public static readonly DateTimeOffset Date = new(2027, 3, 12, 9, 30, 0, TimeSpan.FromHours(-5));

    /// <summary>A reference document, built and saved.</summary>
    /// <param name="Pdf">The saved file.</param>
    /// <param name="Pages">What each page of the saved file draws, read from its content.</param>
    /// <param name="Warnings">What the document said while it was laid out.</param>
    /// <param name="BuiltAt">When it was built, for the test that builds it again later.</param>
    public sealed record Built(string Name, byte[] Pdf, List<PageContent> Pages, IReadOnlyList<LayoutWarning> Warnings, DateTime BuiltAt);

    private static readonly ConcurrentDictionary<string, Lazy<Built>> Cache = new();

    /// <summary>The document of that name, built the first time it is asked for.</summary>
    public static Built Get(string name) => Cache.GetOrAdd(name, key => new Lazy<Built>(() =>
    {
        var doc = Build(key);
        byte[] pdf = Save(doc);
        return new Built(key, pdf, PageContent.OfAll(pdf), doc.Warnings, DateTime.UtcNow);
    })).Value;

    /// <summary>A new document from the builder of that name.</summary>
    public static Document Build(string name) => name switch
    {
        Labels => MailingLabels.Build(),
        Report => DirectoryReport.Build(TestSupport.Asset("logo.png")),
        Signatures => SignaturePage.Build(),
        Listing => ScoreListing.Build(),
        Form => FilledForm.Build(),
        _ => throw new ArgumentException($"There is no reference document \"{name}\"."),
    };

    /// <summary>
    /// Saves a document with <see cref="Date"/> as both of its dates. Without that a save writes the time it
    /// happens at, and two saves of the same document differ.
    /// </summary>
    public static byte[] Save(Document doc)
    {
        // The guide does not say how a flowing document is given its dates: they are set on what Render returns.
        PdfDocument pdf = doc.Render();
        pdf.Info.CreationDate = Date;
        pdf.Info.ModificationDate = Date;
        return TestOutput.Record(pdf.ToArray());
    }

    /// <summary>
    /// A saved file with the digits of its file identifier, the two strings of /ID in its trailer, made zeros.
    /// Every save writes a new random identifier, so two saves of the same document differ in these 64 digits.
    /// </summary>
    /// <remarks>
    /// <see cref="PdfDocument.Reproducible"/> (NUXPDF-20) gives output that is the same every time; ReproducibleOutputTests
    /// compares the reference documents saved with it as they are. These documents are saved without it, as most
    /// applications save, so their identifier is still masked here.
    /// </remarks>
    public static byte[] WithoutFileIdentifier(byte[] pdf)
    {
        string text = Encoding.Latin1.GetString(pdf);
        var identifiers = Regex.Matches(text, @"/ID \[<([0-9A-F]{32})> <([0-9A-F]{32})>\]");
        if (identifiers.Count != 1) throw new InvalidDataException($"A saved file has one /ID with two identifiers of 32 digits; this one has {identifiers.Count}.");
        byte[] masked = (byte[])pdf.Clone();
        foreach (Group digits in new[] { identifiers[0].Groups[1], identifiers[0].Groups[2] })
            Array.Fill(masked, (byte)'0', digits.Index, digits.Length);
        return masked;
    }

    /// <summary>Where two byte arrays first differ, with what is around it, for the message of a failed comparison.</summary>
    public static string FirstDifference(byte[] a, byte[] b)
    {
        int at = 0;
        while (at < a.Length && at < b.Length && a[at] == b[at]) at++;
        if (at == a.Length && at == b.Length) return "They are the same.";
        static string Around(byte[] bytes, int at)
        {
            int from = Math.Max(0, at - 40), to = Math.Min(bytes.Length, at + 40);
            return Regex.Replace(Encoding.Latin1.GetString(bytes, from, to - from), @"[^\x20-\x7E]", ".");
        }
        return $"They are {a.Length} and {b.Length} bytes long and first differ at byte {at}: \"{Around(a, at)}\" against \"{Around(b, at)}\".";
    }
}
