using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using NuxPdf;

/// <summary>
/// The PDFs that the samples of the guide make, in one ZIP file for the website, which links each sample to its PDF.
/// It holds <c>TableBasics/table.pdf</c> and so on, the name of the sample and the name its code gives the file, and the list
/// <c>examples.json</c>: the version of NuxPdf and, for each sample, its files with their SHA-256, the password that opens them, and a remark for
/// the reader. A PDF that shows a reader nothing is not in it (<see cref="WithoutLink"/>), and its sample has no link.
/// </summary>
internal static class GuideExamples
{
    /// <summary>The environment variable that names the file to write.</summary>
    public const string Variable = "NUXPDF_EXAMPLES";
    public const string ListName = "examples.json";

    /// <param name="File">The path that the code of the sample gives, with <c>/</c> between folders.</param>
    public sealed record Made(string File, byte[] Pdf);

    /// <summary>The passwords that open the protected files of the samples.</summary>
    private static readonly string[] Passwords = ["open-me", "open-joined"];

    private const string SameLook = "it looks as that of another sample does: what is new is in the code";
    private const string OtherSigns = "the tests use another font in place of the Japanese one, so the signs are wrong";
    private const string NothingToSee = "what the sample is about cannot be seen on its page";

    /// <summary>
    /// The samples, or single files of them, that the website does not link, each with the reason. All others have to look
    /// like something that a company would send.
    /// </summary>
    public static readonly SortedDictionary<string, string> WithoutLink = new(StringComparer.Ordinal)
    {
        ["ABoldReportLook/bold-long.pdf"] = "it is empty on purpose: the same look without data",
        ["AClassicLook/classic-empty.pdf"] = "it is empty on purpose: the same look without data",
        ["AFontFromItsFiles"] = SameLook,
        ["AFontThatHasTheCharacters"] = "one name shows as boxes on purpose, so that there is a warning",
        ["ASignThatTheBoldFaceLacks"] = NothingToSee,
        ["AttachInvoiceDataFromAFile"] = NothingToSee,
        ["BuildInParallelAndMerge"] = NothingToSee,
        ["CarriedForward/statement-0.pdf"] = "it is empty on purpose: a statement without payments",
        ["CarriedForward/statement-1.pdf"] = "it has one line on purpose: a statement with one payment",
        ["DrawWithAFontOfYourOwn"] = SameLook,
        ["FillInALockedFormForMany/locked-Grace.pdf"] = "it is the first file with another name",
        ["FillInALockedFormForMany/locked-Linus.pdf"] = "it is the first file with another name",
        ["FillInWithAFontOfYourOwn"] = OtherSigns,
        ["FontsInsideTheApplication"] = SameLook,
        ["InvoiceFromYourClasses/invoice-2027-015.pdf"] = "it is empty on purpose: an invoice without lines",
        ["MeasureAndPlaceText"] = NothingToSee,
        ["NamesFromManyCountries"] = OtherSigns,
        ["NoSetup"] = NothingToSee,
        ["SameBytesEveryTime"] = NothingToSee,
        ["SaveAsPdfA"] = NothingToSee,
        ["SaveAsynchronously"] = NothingToSee,
        ["SaveToAStreamOrBytes"] = NothingToSee,
        ["SayThatItIsPdfUa"] = NothingToSee,
        ["TagWhatYouDraw"] = NothingToSee,
        ["TakePagesOut/page-1.pdf"] = "its page is in the first file too",
        ["TakePagesOut/page-2.pdf"] = "its page is in the first file too",
        ["TakePagesOut/page-3.pdf"] = "its page is in the first file too",
        ["WithoutTags"] = NothingToSee,
    };

    private const string Signed = "The certificate is made for this example, so a viewer says that it does not trust the signature.";

    /// <summary>The version the packages of this build have, without the commit.</summary>
    public static string Version { get; } =
        typeof(PdfDocument).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    /// <summary>The PDFs in the folder that were written since the last call, in the order of their names.</summary>
    public static List<Made> TakeWritten(string folder)
    {
        // A file that was taken gets a time that no new file has, so a file written again is seen, however soon.
        var taken = DateTime.UnixEpoch;
        var written = new List<Made>();
        foreach (string path in Directory.GetFiles(folder, "*.pdf", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            if (File.GetLastWriteTimeUtc(path) == taken) continue;
            written.Add(new Made(Path.GetRelativePath(folder, path).Replace('\\', '/'), File.ReadAllBytes(path)));
            File.SetLastWriteTimeUtc(path, taken);
        }
        return written;
    }

    public static byte[] Zip(SortedDictionary<string, List<Made>> samples)
    {
        var shown = samples.Where(sample => !WithoutLink.ContainsKey(sample.Key))
            .Select(sample => (sample.Key, Value: sample.Value.Where(made => !WithoutLink.ContainsKey(sample.Key + "/" + made.File)).ToList()))
            .Where(sample => sample.Value.Count > 0).ToList();
        var list = new
        {
            version = Version,
            samples = shown.ToDictionary(sample => sample.Key, sample => sample.Value.Select(made =>
            {
                var entry = new Dictionary<string, string> { ["file"] = made.File, ["sha256"] = Convert.ToHexStringLower(SHA256.HashData(made.Pdf)) };
                if (PasswordOf(made) is { } password) entry["password"] = password;
                if (IsSigned(made)) entry["note"] = Signed;
                return entry;
            })),
        };
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(ListName, JsonSerializer.SerializeToUtf8Bytes(list, new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            foreach (var (sample, files) in shown)
                foreach (var made in files) Add(sample + "/" + made.File, made.Pdf);

            void Add(string name, byte[] content)
            {
                using var entry = archive.CreateEntry(name, CompressionLevel.SmallestSize).Open();
                entry.Write(content);
            }
        }
        return zip.ToArray();
    }

    private static bool IsSigned(Made made) =>
        PdfDocument.Open(made.Pdf, PasswordOf(made) ?? "").Form?.Fields.Any(field => field.Type == PdfFieldType.Signature && field.Dictionary.ContainsKey("V")) ?? false;

    /// <summary>The password a reader has to type to open the file, or null when it opens without one.</summary>
    private static string? PasswordOf(Made made)
    {
        foreach (string? password in (string?[])[null, .. Passwords])
        {
            try
            {
                PdfDocument.Open(made.Pdf, password ?? "");
                return password;
            }
            catch (PdfPasswordException) { }
        }
        throw new InvalidOperationException($"{made.File} opens with none of the passwords in {nameof(GuideExamples)}. Add its password there.");
    }
}
