using System.Text;
using NuxPdf;
using NuxPdf.Objects;

/// <summary>What <see cref="TestSupport.InTime"/> throws. tools/TestParts knows a test that was too slow by the name of this class.</summary>
internal sealed class TooSlowException(string message) : Exception(message);

/// <summary>Helpers shared by every test class: test assets, plain assertions and document round trips.</summary>
internal static class TestSupport
{
    public static string Asset(string name) => Path.Combine(AppContext.BaseDirectory, "assets", name);

    public static void Equal<T>(T expected, T actual, string what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"{what} expected <{expected}> but was <{actual}>");
    }
    public static void True(bool condition, string what) { if (!condition) throw new Exception(what); }

    /// <summary>
    /// Every check that one time is not too long beside another, and every limit on a time that is less than about ten
    /// times what was measured. It fails as any other check does, on a developer's machine too. On GitHub's machines,
    /// which are slow and shared, tools/TestParts makes a warning of this failure and of no other. A limit that only
    /// stops work which never ends is far above what the work takes, and is checked with <see cref="True"/>.
    /// </summary>
    public static void InTime(bool condition, string what) { if (!condition) throw new TooSlowException(what); }
    public static void Near(double expected, double actual, string what = "") { if (!(Math.Abs(expected - actual) <= 0.01)) throw new Exception($"{what} expected {expected} but was {actual}"); }
    public static void Throws<T>(Action a) where T : Exception
    {
        try { a(); } catch (T) { return; }
        throw new Exception($"expected {typeof(T).Name}");
    }

    /// <summary>All text-showing operands of a page, decoded as Latin-1 (enough for standard-font text).</summary>
    public static string ContentOf(PdfPage page)
    {
        var sb = new StringBuilder();
        var c = page.Dictionary.Get("Contents");
        IEnumerable<PdfObject> streams = c is PdfArray a ? a.Items.Select(i => i.Resolve()) : new[] { c! };
        foreach (var s in streams.OfType<PdfStream>()) sb.Append(Encoding.Latin1.GetString(s.Decode())).Append('\n');
        return sb.ToString();
    }

    /// <summary>
    /// The document as it comes back from being saved. It is opened with <see cref="PdfOpenOptions.Strict"/>, so
    /// every test that uses this also checks that a file this library wrote needs no repair: strict mode
    /// throws where the default mode would only add to <see cref="PdfDocument.Warnings"/>.
    /// </summary>
    public static PdfDocument RoundTrip(PdfDocument d) => PdfDocument.Open(TestOutput.Record(d.ToArray()), new PdfOpenOptions { Strict = true });

    /// <summary>
    /// Saves a document all pages of which were removed, so that what belonged to them is taken out: with an empty page,
    /// as a document without any is not saved. That page is taken out again. Returns the bytes.
    /// </summary>
    public static byte[] SavedWithoutItsPages(PdfDocument doc)
    {
        Equal(0, doc.Pages.Count, "pages left:");
        doc.AddPage();
        var saved = doc.ToArray();
        doc.RemovePage(0);
        return saved;
    }

    /// <summary>
    /// The font programs embedded in a saved file: every stream that a dictionary in the file names as its
    /// FontFile, FontFile2 or FontFile3, counted once however many fonts name it.
    /// </summary>
    public static IReadOnlyList<PdfStream> FontPrograms(byte[] pdf, string password = "")
    {
        var programs = new List<PdfStream>();
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var waiting = new Stack<PdfObject>();
        waiting.Push(PdfDocument.Open(pdf, password).Trailer);
        while (waiting.TryPop(out var next))
        {
            if (!seen.Add(next)) continue;
            switch (next)
            {
                case PdfRef reference: waiting.Push(reference.Value); break;
                case PdfStream stream: waiting.Push(stream.Dictionary); break;
                case PdfArray array: foreach (var item in array.Items) waiting.Push(item); break;
                case PdfDictionary dictionary:
                    foreach (var (key, value) in dictionary.Entries)
                    {
                        if (key is "FontFile" or "FontFile2" or "FontFile3" && value.Resolve() is PdfStream program && !programs.Contains(program)) programs.Add(program);
                        waiting.Push(value);
                    }
                    break;
            }
        }
        return programs;
    }

    /// <summary>
    /// What code outside the library can write on an object of this type once it exists: every property with a
    /// public setter that is not init-only, and every public field that is not read-only. Inherited ones count.
    /// </summary>
    public static IReadOnlyList<string> WritableMembers(Type type)
    {
        const System.Reflection.BindingFlags publicInstance = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
        var writable = new List<string>();
        foreach (var property in type.GetProperties(publicInstance))
        {
            if (property.SetMethod is not { IsPublic: true } setter) continue;
            bool initOnly = setter.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(System.Runtime.CompilerServices.IsExternalInit));
            if (!initOnly) writable.Add(property.Name);
        }
        foreach (var field in type.GetFields(publicInstance))
            if (!field.IsInitOnly) writable.Add(field.Name);
        return writable;
    }
}
