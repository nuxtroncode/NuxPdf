using System.Reflection;
using System.Runtime.Versioning;
using System.Security.Cryptography.X509Certificates;
using NuxPdf;
using NuxPdf.Fonts;
using NuxPdf.Layout;
using NuxPdf.Signing;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-259. In a browser (Blazor WebAssembly) .NET has no AES, no MD5 and no certificates. What needs them is refused there with a
/// message that says why and what to do. Internal switches stand in for the browser here; nothing else may be refused by them.
/// </summary>
public static class InABrowserTests
{
    private const string Open = "This PDF is protected with a password, and NuxPdf cannot open such a file in a browser (Blazor WebAssembly): .NET has no AES and no MD5 there, and decrypting takes them. Open the file in a program on a server, for example in a web API that the page calls.";
    private const string Save = "This document is to be saved with a password, and NuxPdf cannot do that in a browser (Blazor WebAssembly): .NET has no AES there, and encrypting takes it. Nothing was saved. Protect the document in a program on a server, for example in a web API that the page calls. Or call Security.RemoveEncryption() to save it without protection.";
    private const string Sign = "NuxPdf cannot sign in a browser (Blazor WebAssembly), also not with a key that is elsewhere: .NET has neither certificates nor signatures there. The PDF can be made in the browser. Sign it in a program on a server, for example in a web API that the page calls.";

    [Theory]
    [InlineData("enc-rc4.pdf")]
    [InlineData("enc-aes128.pdf")]
    [InlineData("enc-aes256.pdf")]
    public static async Task AProtectedFileIsNotOpened(string name)
    {
        // With the right password, a wrong one and none: the password is not what is wrong.
        foreach (string? password in new[] { "owner", "user", "nope", null })
        {
            var options = new PdfOpenOptions { Password = password, AsInABrowser = true };
            byte[] file = File.ReadAllBytes(Asset(name));
            Equal(Open, Assert.Throws<PdfNotSupportedException>(() => PdfDocument.Open(file, options)).Message);
            Equal(Open, Assert.Throws<PdfNotSupportedException>(() => PdfDocument.Open(Asset(name), options)).Message);
            Equal(Open, Assert.Throws<PdfNotSupportedException>(() => PdfDocument.Open(new MemoryStream(file), options)).Message);
            Equal(Open, (await Assert.ThrowsAsync<PdfNotSupportedException>(() => PdfDocument.OpenAsync(new MemoryStream(file), options, TestContext.Current.CancellationToken))).Message);
        }
        // The same call opens it anywhere else.
        True(PdfDocument.Open(Asset(name), new PdfOpenOptions { Password = "owner" }).Security.HasOwnerAccess, name + " opens outside of a browser");
    }

    [Fact]
    public static void AFileWithoutProtectionIsOpenedChangedAndSaved()
    {
        var pdf = PdfDocument.Open(Asset("form.pdf"), new PdfOpenOptions { AsInABrowser = true });
        pdf.Security.AsInABrowser = true;
        pdf.Form!["name"].SetValue("Anna");
        Equal("Anna", PdfDocument.Open(pdf.ToArray()).Form!["name"].Value);
    }

    [Fact]
    public static async Task ADocumentIsNotSavedWithAPassword()
    {
        var doc = new Document { Title = "Confidential" };
        doc.AddSection().AddParagraph("For your eyes only.");
        var pdf = doc.Render();
        pdf.Security.AsInABrowser = true;
        pdf.Security.Encrypt("open-me", "change-me");

        using var stream = new MemoryStream();
        Equal(Save, Assert.Throws<PdfNotSupportedException>(() => pdf.Save(stream)).Message);
        Equal(Save, (await Assert.ThrowsAsync<PdfNotSupportedException>(() => pdf.SaveAsync(stream, TestContext.Current.CancellationToken))).Message);
        Equal(0L, stream.Length, "bytes in the stream");
        Equal(Save, Assert.Throws<PdfNotSupportedException>(() => pdf.ToArray()).Message);

        // A file that is there stays as it is, with nothing beside it.
        string folder = Directory.CreateTempSubdirectory("nuxpdf-browser-").FullName;
        try
        {
            string path = Path.Combine(folder, "a.pdf");
            File.WriteAllText(path, "before");
            Equal(Save, Assert.Throws<PdfNotSupportedException>(() => pdf.Save(path)).Message);
            Equal(Save, (await Assert.ThrowsAsync<PdfNotSupportedException>(() => pdf.SaveAsync(path, TestContext.Current.CancellationToken))).Message);
            Equal("before", File.ReadAllText(path));
            Equal(1, Directory.GetFileSystemEntries(folder).Length, "files in the folder");
        }
        finally { Directory.Delete(folder, recursive: true); }

        // What the message says to do works, and so does the same document outside of a browser.
        pdf.Security.RemoveEncryption();
        True(!PdfDocument.Open(pdf.ToArray()).Security.WasEncrypted, "saved without protection");
        pdf.Security.AsInABrowser = false;
        pdf.Security.Encrypt("open-me", "change-me");
        True(PdfDocument.Open(pdf.ToArray(), "change-me").Security.WasEncrypted, "protected outside of a browser");
    }

    [Fact]
    public static void NothingIsSigned()
    {
        Equal(Sign, Assert.Throws<PdfNotSupportedException>(() => new PdfSigner(inABrowser: true)).Message);
        // A program for the browser is told while it is compiled: the compiler knows by this mark.
        Equal("browser", Assert.Single(typeof(PdfSigner).GetCustomAttributes<UnsupportedOSPlatformAttribute>()).PlatformName);
        // Outside of one, both constructors do what they did.
        _ = new PdfSigner(TestCertificates.Of("Anna"));
        Assert.Throws<ArgumentNullException>(() => new PdfSigner(null!));
        Assert.Throws<ArgumentNullException>(() => new PdfSigner((X509Certificate2)null!, (_, _) => Task.FromResult(Array.Empty<byte>())));
    }

    /// <summary>What tells the linker of a program that it may leave out what the program does not use, and that no warning is hidden.</summary>
    [Fact]
    public static void EveryPackageSaysThatItCanBeTrimmedAndCompiledAheadOfTime()
    {
        foreach (var assembly in new[] { typeof(PdfDocument).Assembly, typeof(PdfSigner).Assembly, typeof(BundledFontFiles).Assembly })
            foreach (string mark in new[] { "IsTrimmable", "IsAotCompatible" })
                Equal("True", assembly.GetCustomAttributes<AssemblyMetadataAttribute>().SingleOrDefault(one => one.Key == mark)?.Value, $"{mark} of {assembly.GetName().Name}");
    }
}
