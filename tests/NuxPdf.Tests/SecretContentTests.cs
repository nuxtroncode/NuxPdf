using System.Text;
using NuxPdf;
using Xunit;
using static TestSupport;

/// <summary>NUXPDF-169. What a protected file holds does not go into a warning, which a program may log.</summary>
public static class SecretContentTests
{
    private static string Messages(byte[] file, string password = "")
    {
        var doc = PdfDocument.Open(file, password);
        doc.ToArray();
        // Object 5 of the files here.
        _ = doc.Pages[0].Dictionary.Get("Extra");
        return string.Join('\n', doc.Warnings.Select(warning => warning.Message));
    }

    [Theory]
    [InlineData("SECRET", "A word at byte")]
    [InlineData("]", "A character at byte")]
    [InlineData("[1 7SECRET]", "What stands at byte")]
    [InlineData("[1e7]", "A number at byte")]
    [InlineData("<</A 1 SECRET>>", "and has another character there")]
    public static void WhatAnObjectStreamOfAProtectedFileHoldsIsNotQuoted(string fifth, string said)
    {
        byte[] body = Encoding.Latin1.GetBytes(fifth);
        string open = Messages(HarmfulFileCostTests.WithPacked(body));
        Assert.Contains("'", open, StringComparison.Ordinal);
        string secret = Messages(HarmfulFileCostTests.WithPacked(body, new RawPdf.Rc4Protection("user", "owner", true)), "owner");
        Assert.Contains(said, secret, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET", secret, StringComparison.Ordinal);
        Assert.DoesNotContain("'", secret, StringComparison.Ordinal);
    }

    [Fact]
    public static void WhatANodeOfThePageTreeOfAProtectedFileSaysItIsIsNotQuoted()
    {
        string Said(RawPdf.Rc4Protection? protection) => Messages(RawPdf.Build("/Root 1 0 R " + protection?.TrailerEntries, "<</Type /Catalog /Pages 2 0 R>>",
            "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200]>>", "<</Type /SECRET>>"), protection is null ? "" : "owner");
        Assert.Contains("of the type 'SECRET' (/Type)", Said(null), StringComparison.Ordinal);
        string secret = Said(new RawPdf.Rc4Protection("user", "owner", true));
        Assert.Contains("of another type (/Type)", secret, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET", secret, StringComparison.Ordinal);
    }

    [Fact]
    public static void ADateThatIsNoDateIsNotQuoted()
    {
        var protection = new RawPdf.Rc4Protection("user", "owner", true);
        byte[] file = RawPdf.Build("/Root 1 0 R /Info 4 0 R " + protection.TrailerEntries, "<</Type /Catalog /Pages 2 0 R>>",
            "<</Type /Pages /Kids [3 0 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200]>>",
            $"<</CreationDate {RawPdf.Hex(protection.Encrypt(4, "SECRET"u8.ToArray()))}>>");
        string said = Messages(file, "owner");
        Assert.Contains("(/CreationDate) is a string, which is not a date", said, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET", said, StringComparison.Ordinal);
    }
}
