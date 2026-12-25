using NuxPdf;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-20 for protected files. Encryption needs values nobody can predict, so a document that would be saved
/// protected is not saved with <see cref="PdfDocument.Reproducible"/> on. An opened file keeps its first file
/// identifier, except where its protection is kept and its key is made from that identifier: RC4 and AES-128.
/// </summary>
public static partial class ProtectionKeptTests
{
    private static string Hex(byte[] bytes) => Convert.ToHexString(bytes);

    private static void AssertRefused(PdfDocument doc, string what)
    {
        var refused = Assert.Throws<InvalidOperationException>(() => doc.ToArray());
        foreach (string said in new[] { "protected", "Reproducible", "cannot be done", "predict", "Security.RemoveEncryption()", "set Reproducible to false" })
            Assert.True(refused.Message.Contains(said, StringComparison.Ordinal), $"{what}: the message says '{said}': {refused.Message}");
        using var stream = new MemoryStream();
        Assert.Throws<InvalidOperationException>(() => doc.Save(stream));
        var task = doc.SaveAsync(stream, TestContext.Current.CancellationToken);
        True(task.IsFaulted && task.Exception!.InnerException is InvalidOperationException, what + ": SaveAsync is refused too");
        Equal(0L, stream.Length, what + ": nothing was written");
    }

    [Theory]
    [MemberData(nameof(KindNames))]
    public static void AProtectedDocumentIsNotSavedReproducibleUntilItsProtectionIsRemoved(string name)
    {
        byte[] original = Protected(KindNamed(name));
        var kept = PdfDocument.Open(original, Owner);
        kept.Reproducible = true;
        AssertRefused(kept, name + ", its protection kept");
        kept.Security.Encrypt("new user", "new owner");
        AssertRefused(kept, name + ", protected anew");
        kept.Security.RemoveEncryption();
        byte[] saved = kept.ToArray();
        Assert.Equal(saved, kept.ToArray());
        var again = PdfDocument.Open(original, Owner);
        again.Reproducible = true;
        again.Security.RemoveEncryption();
        Assert.Equal(saved, TestOutput.Record(again.ToArray()));
        False(PdfDocument.Open(saved).Security.WasEncrypted, name + ": saved without protection");
        AssertReadsRight(PdfDocument.Open(saved, new PdfOpenOptions { Strict = true }), name);
        // Switched off, it is saved protected again, as before.
        kept.Reproducible = false;
        kept.Security.Encrypt("new user", "new owner");
        True(PdfDocument.Open(kept.ToArray(), "new owner").Security.HasOwnerAccess, name + ": protected without the option");
    }

    [Fact]
    public static void ANewDocumentToBeProtectedAndTheProtectedAssetsAreNotSavedReproducible()
    {
        var made = new PdfDocument { Reproducible = true };
        made.AddPage();
        made.Security.Encrypt("", "owner");
        AssertRefused(made, "a new document");
        foreach (string asset in new[] { "enc-rc4.pdf", "enc-aes128.pdf", "enc-aes256.pdf", "enc-aes256-edge-checks.pdf", "enc-aes256-edge-keys.pdf" })
        {
            var doc = PdfDocument.Open(Asset(asset), Owner);
            doc.Reproducible = true;
            AssertRefused(doc, asset);
        }
    }

    [Theory]
    [MemberData(nameof(KindNames))]
    public static void AnOpenedProtectedFileKeepsItsFirstIdentifierUnlessItsKeyIsMadeFromIt(string name)
    {
        var kind = KindNamed(name);
        byte[] original = Protected(kind);

        // Protection kept: AES-256 keeps its key and its first identifier; RC4 and AES-128 get a new key, made from a new one.
        byte[] first = PdfDocument.Open(original, Owner).ToArray(), second = PdfDocument.Open(original, Owner).ToArray();
        var (one, two) = (ReproducibleOutputTests.Identifiers(first), ReproducibleOutputTests.Identifiers(second));
        Equal(kind.R >= 5, one.First == Hex(Id), name + ": the first identifier kept");
        Equal(kind.R >= 5, one.First == two.First, name + ": the same first identifier on two saves");
        True(one.Second != Hex(Id) && one.Second != two.Second, name + ": a new second identifier on each save");
        AssertKept(original, first, name);
        AssertKept(original, PdfDocument.Open(first, Owner).ToArray(), name + ", saved again");

        // Protected anew with AES-256, or saved without protection: the first identifier is kept.
        var replaced = PdfDocument.Open(original, Owner);
        replaced.Security.Encrypt("new user", "new owner");
        byte[] protectedAnew = TestOutput.Record(replaced.ToArray(), "new owner");
        Equal(Hex(Id), ReproducibleOutputTests.Identifiers(protectedAnew).First, name + ": protected anew");
        True(PdfDocument.Open(protectedAnew, "new owner").Security.HasOwnerAccess && !PdfDocument.Open(protectedAnew, "new user").Security.HasOwnerAccess, name + ": both new passwords open it");
        Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(protectedAnew, Owner));

        foreach (bool reproducible in new[] { false, true })
        {
            var removed = PdfDocument.Open(original, Owner);
            removed.Security.RemoveEncryption();
            removed.Reproducible = reproducible;
            byte[] plain = TestOutput.Record(removed.ToArray());
            Equal(Hex(Id), ReproducibleOutputTests.Identifiers(plain).First, $"{name}: protection removed, reproducible {reproducible}");
            AssertReadsRight(PdfDocument.Open(plain), name + ", protection removed");
        }
    }

    [Fact]
    public static void TheProtectedAssetsKeepTheirFirstIdentifierWhereTheyAreAes256()
    {
        foreach (string asset in new[] { "enc-rc4.pdf", "enc-aes128.pdf", "enc-aes256.pdf", "enc-aes256-edge-checks.pdf", "enc-aes256-edge-keys.pdf" })
        {
            byte[] original = File.ReadAllBytes(Asset(asset));
            var (_, id, _) = Protection(original);
            var doc = PdfDocument.Open(original, Owner);
            bool aes256 = doc.Security.Algorithm == PdfEncryptionAlgorithm.Aes256;
            byte[] saved = TestOutput.Record(doc.ToArray(), Owner);
            Equal(aes256, Protection(saved).Id.AsSpan().SequenceEqual(id), asset + ": the first identifier kept");
            foreach (string password in new[] { User, Owner })
                Equal(password == Owner, PdfDocument.Open(saved, password).Security.HasOwnerAccess, $"{asset}, '{password}'");
        }
    }
}
