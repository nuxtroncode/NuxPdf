using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

public static class EncryptionTests
{
    [Fact]
    public static void EncryptedFilesOpenWithEitherPassword()
    {
        foreach (var name in new[] { "enc-rc4.pdf", "enc-aes128.pdf", "enc-aes256.pdf" })
        {
            Throws<PdfPasswordException>(() => PdfDocument.Open(Asset(name)));
            Throws<PdfPasswordException>(() => PdfDocument.Open(Asset(name), "nope"));
            var asUser = PdfDocument.Open(Asset(name), "user");
            True(asUser.Security.WasEncrypted && !asUser.Security.HasOwnerAccess, name + ": user access");
            Equal(3, asUser.Form.Fields.Count, name + ": content readable");
            Throws<PdfPasswordException>(() => new PdfDocument().ImportPages(asUser));
            // These files permit filling in, so a copy with nothing but fields set is saved (NUXPDF-142). Anything else is not.
            True(asUser.Security.Permissions.HasFlag(PdfPermissions.FillForms), name + ": permits filling in");
            asUser.Info.Title = "Another title";
            Throws<PdfPasswordException>(() => asUser.ToArray());
            var asOwner = PdfDocument.Open(Asset(name), "owner");
            True(asOwner.Security.HasOwnerAccess, name + ": owner access");
            True(ContentOf(asOwner.Pages[0]).Contains("Name:"), name + ": streams decrypted");
            // Saved with its protection unless asked otherwise (NUXPDF-64).
            byte[] saved = asOwner.ToArray();
            Throws<PdfPasswordException>(() => PdfDocument.Open(saved));
            var kept = PdfDocument.Open(saved, "user");
            True(kept.Security.WasEncrypted && ContentOf(kept.Pages[0]).Contains("Name:"), name + ": saved with its protection");
            asOwner.Security.RemoveEncryption();
            var plain = PdfDocument.Open(asOwner.ToArray());
            True(!plain.Security.WasEncrypted && ContentOf(plain.Pages[0]).Contains("Name:"), name + ": saved in the clear once asked");
        }
    }

    [Fact]
    public static void EncryptionRoundTrips()
    {
        var doc = new PdfDocument();
        doc.Info.Title = "S\u00E9cret \u2713";
        doc.AddPage().Graphics.DrawString("Classified", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 50, 50);
        doc.Security.Encrypt("open", "own", PdfPermissions.Print);
        var bytes = TestOutput.Record(doc.ToArray(), "open");
        string raw = Encoding.Latin1.GetString(bytes);
        True(!raw.Contains("Classified") && !raw.Contains("cret"), "nothing readable in the file");
        doc.CompressObjects = false;
        True(Encoding.Latin1.GetString(doc.ToArray()).Contains("/AESV3"), "encryption dictionary written");
        doc.CompressObjects = true;
        Throws<PdfPasswordException>(() => PdfDocument.Open(bytes));
        var user = PdfDocument.Open(bytes, "open");
        True(!user.Security.HasOwnerAccess, "user password gives user access");
        Equal(PdfPermissions.Print, user.Security.Permissions);
        var owner = PdfDocument.Open(bytes, "own");
        True(owner.Security.HasOwnerAccess, "owner password gives owner access");
        Equal("S\u00E9cret \u2713", owner.Info.Title);
        True(ContentOf(owner.Pages[0]).Contains("(Classified)"), "content decrypts");
        Throws<ArgumentException>(() => doc.Security.Encrypt("x", ""));
    }

    // ---- the longest password (NUXPDF-183) ----------------------------------------------------------------

    // Adobe Reader says that a file is damaged when its catalog is in an encrypted object stream: it reads the catalog before it asks for the password.
    [Theory]
    [InlineData(null)]
    [InlineData("enc-rc4.pdf")]
    [InlineData("enc-aes128.pdf")]
    [InlineData("enc-aes256.pdf")]
    public static void TheCatalogOfAProtectedFileIsNotInAnObjectStream(string? asset)
    {
        foreach (string toOpen in asset is null ? new[] { "open", "" } : ["user"])
        {
            var doc = asset is null ? new PdfDocument() : PdfDocument.Open(Asset(asset), "owner");
            if (asset is null)
            {
                doc.AddPage().Graphics.DrawString("Classified", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 50, 50);
                True(CatalogStandsByItself(doc.ToArray()) is false, "without protection it is packed with the rest");
                doc.Security.Encrypt(toOpen, "own");
            }
            byte[] saved = TestOutput.Record(doc.ToArray(), toOpen);
            True(Encoding.Latin1.GetString(saved).Contains("/ObjStm"), "the other objects are packed");
            True(CatalogStandsByItself(saved), "the catalog can be read without the password");
            Equal(doc.Pages.Count, PdfDocument.Open(saved, toOpen).Pages.Count);
        }
    }

    /// <summary>NUXPDF-327. Objects that are only references, between the trailer and the catalog, were in the encrypted object stream.</summary>
    [Theory]
    [InlineData("4 0 R")]
    [InlineData("5 0 R")]
    public static void TheTrailerOfAProtectedFileNamesTheCatalogItself(string root)
    {
        var doc = PdfDocument.Open(RawPdf.Build("/Root " + root, "<</Type /Catalog /Pages 2 0 R /Lang (en) /Mine 5 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 99 99]>>", "1 0 R", "4 0 R"));
        doc.Security.Encrypt("user", "owner");
        for (int i = 0; i < 2; i++)
        {
            byte[] saved = TestOutput.Record(doc.ToArray(), "user");
            True(Encoding.Latin1.GetString(saved).Contains("/ObjStm") && CatalogStandsByItself(saved), "the trailer leads straight to a catalog that stands by itself");
            doc = PdfDocument.Open(saved, new PdfOpenOptions { Password = "owner", Strict = true });
            Assert.Single(doc.Pages);
        }
    }

    private static bool CatalogStandsByItself(byte[] pdf)
    {
        string raw = Encoding.Latin1.GetString(pdf);
        string number = Regex.Matches(raw, @"/Root (\d+) 0 R")[^1].Groups[1].Value;
        return Regex.IsMatch(raw, $@"\n{number} 0 obj\n<<[^\n]*/Type /Catalog");
    }

    private static string Repeated(string text, int times) => string.Concat(Enumerable.Repeat(text, times));

    /// <summary>The first preview cut a password at 127 bytes without a word, so a file opened with less than it was protected with.</summary>
    [Fact]
    public static void APasswordOfMoreThan127BytesIsRefusedWhereAFileIsEncrypted()
    {
        var doc = new PdfDocument();
        doc.AddPage();
        // Counted in bytes, not in letters: an e with an accent has 2, a tick 3 and a smiley 4.
        foreach (var (password, bytes) in new[] { (Repeated("a", 128), 128), (Repeated("\u00E9", 64), 128), (Repeated("\u2713", 43), 129), (Repeated("\U0001F600", 32), 128) })
        {
            var user = Assert.Throws<ArgumentException>(() => doc.Security.Encrypt(password, "own"));
            var owner = Assert.Throws<ArgumentException>(() => doc.Security.Encrypt("open", password));
            Equal(("userPassword", "ownerPassword"), (user.ParamName, owner.ParamName));
            foreach (var refused in new[] { user, owner })
                Assert.StartsWith($"The password is {bytes} bytes long in UTF-8, and a PDF takes 127 at most", refused.Message);
            True(!user.Message.Contains(password), "the password is not in the message");
        }
        True(!doc.Security.WillEncrypt, "nothing was set");
        doc.Security.Encrypt("open", "own");
        Assert.Throws<ArgumentException>(() => doc.Security.Encrypt("other", Repeated("a", 128)));
        True(PdfDocument.Open(doc.ToArray(), "open").Security.WasEncrypted, "the passwords stay as they were");
    }

    [Theory]
    [InlineData("a", 127)]
    [InlineData("\u00E9", 63)]
    [InlineData("\u2713", 42)]
    [InlineData("\U0001F600", 31)]
    public static void EveryLetterOfTheLongestPasswordCounts(string letter, int times)
    {
        string user = Repeated(letter, times), owner = "o" + Repeated(letter, times - 1);
        var doc = new PdfDocument();
        doc.AddPage();
        doc.Security.Encrypt(user, owner);
        byte[] saved = TestOutput.Record(doc.ToArray(), user);
        True(!PdfDocument.Open(saved, user).Security.HasOwnerAccess, "opens with the user password");
        True(PdfDocument.Open(saved, owner).Security.HasOwnerAccess, "and with the owner password");
        Throws<PdfPasswordException>(() => PdfDocument.Open(saved, Repeated(letter, times - 1)));
        Throws<PdfPasswordException>(() => PdfDocument.Open(saved, owner[..^letter.Length]));
    }

    /// <summary>
    /// Two files whose passwords were cut when they were made: one by the first preview of NuxPdf, one by Apache PDFBox
    /// 3.0.8. The user password is 200 bytes and is cut within a letter; the owner password is 200 digits.
    /// </summary>
    [Theory]
    [InlineData("enc-aes256-long-passwords.pdf")]
    [InlineData("enc-aes256-long-passwords-pdfbox.pdf")]
    public static void AFileMadeWithALongerPasswordStillOpensWithIt(string asset)
    {
        string user = Repeated("\u00E9", 100), owner = Repeated("0123456789", 20);
        True(PdfDocument.Open(Asset(asset), user) is { Security.HasOwnerAccess: false }, "the user password");
        Throws<PdfPasswordException>(() => PdfDocument.Open(Asset(asset), Repeated("\u00E9", 63)));
        Throws<PdfPasswordException>(() => PdfDocument.Open(Asset(asset), owner[..126]));
        foreach (string password in new[] { owner, owner[..127] })
        {
            var doc = PdfDocument.Open(Asset(asset), password);
            True(doc.Security.HasOwnerAccess, "the owner password");
            Assert.Contains("(Protected with long passwords)", ContentOf(doc.Pages[0]));
            // It is saved with the protection it has, and opens with the same passwords as before.
            byte[] kept = doc.ToArray();
            True(PdfDocument.Open(kept, owner).Security.HasOwnerAccess && !PdfDocument.Open(kept, user).Security.HasOwnerAccess, "the copy");
        }
    }

    // ---- from the code review; a test with a KnownDefect trait starts to fail when its ticket is fixed ----

    /// <summary>An asset with one piece of its text rewritten, the way the review damaged encryption dictionaries.</summary>
    private static byte[] Rewritten(string asset, string from, string to)
    {
        string text = Encoding.Latin1.GetString(File.ReadAllBytes(Asset(asset)));
        True(text.Contains(from), $"{asset} contains '{from}'");
        return Encoding.Latin1.GetBytes(text.Replace(from, to));
    }

    /// <summary>The same file with its pointer to the cross-reference table spoiled, so the reader has to rebuild.</summary>
    private static byte[] WithoutStartXref(byte[] pdf)
    {
        string text = Encoding.Latin1.GetString(pdf);
        int at = text.LastIndexOf("startxref", StringComparison.Ordinal);
        True(at > 0, "the file has a startxref");
        return Encoding.Latin1.GetBytes(text[..at] + "startxrex" + text[(at + 9)..]);
    }

    // NUXPDF-21. Until it was fixed, each of these files opened without an error, reported itself as unencrypted
    // and was saved as noise.
    [Theory]
    [InlineData("enc-rc4.pdf", "/Filter /Standard", "/Filter /Standarx")]      // a security handler the library does not have
    [InlineData("enc-aes128.pdf", "/Filter /Standard", "/Filter /Standarx")]
    [InlineData("enc-aes256.pdf", "/Filter /Standard", "/Filter /Standarx")]
    [InlineData("enc-aes128.pdf", "/V 4 >>", "/V 9 >>")]                       // an encryption version it does not know
    [InlineData("enc-rc4.pdf", "/V 2 >>", "/V 3 >>")]                          // version 3 was never published
    [InlineData("enc-aes128.pdf", "/CFM /AESV2", "/CFM /AESV9")]               // a crypt filter method it does not know
    [InlineData("enc-rc4.pdf", "/R 3 /U", "/R 7 /U")]                          // a revision it does not know
    [InlineData("enc-aes128.pdf", "/R 4 /StmF", "/R 6 /StmF")]                 // a revision that does not go with the version
    [InlineData("enc-aes256.pdf", "/R 6 /StmF", "/R 4 /StmF")]
    public static void UnsupportedEncryptionIsRejected(string asset, string from, string to)
    {
        var data = Rewritten(asset, from, to);
        foreach (var password in new[] { "", "user", "owner" })
        {
            var refused = Assert.Throws<PdfNotSupportedException>(() => PdfDocument.Open(data, password));
            Assert.Contains("not supported", refused.Message);
        }
        // The same when the cross-reference table is damaged as well and the file has to be rebuilt first.
        foreach (var password in new[] { "", "owner" })
            Assert.Throws<PdfNotSupportedException>(() => PdfDocument.Open(WithoutStartXref(data), password));
    }

    [Theory]
    [InlineData("enc-aes128.pdf")]
    [InlineData("enc-aes256.pdf")]
    public static void ACryptFilterThatIsNamedButNotDefinedIsRejected(string asset)
    {
        // /StmF and /StrF still say StdCF, and the dictionary no longer defines a filter of that name. Taking
        // that for "not encrypted" gave back the encrypted bytes as the page content. It is refused as every
        // crypt filter is that NuxPdf cannot apply (CryptFilterTests has the others).
        var data = Rewritten(asset, "/StdCF << /AuthEvent", "/StdCX << /AuthEvent");
        foreach (var password in new[] { "", "user", "owner" })
        {
            var refused = Assert.Throws<PdfNotSupportedException>(() => PdfDocument.Open(data, password));
            Assert.Contains("the crypt filter 'StdCF', which the file does not define", refused.Message);
        }
    }

    [Theory]
    [InlineData("enc-aes128.pdf")]
    [InlineData("enc-aes256.pdf")]
    public static void AFileThatSaysItsStreamsAndStringsAreNotEncryptedStillOpens(string asset)
    {
        // Identity is the standard's way of saying "not encrypted", and it needs no definition. The content of
        // these files is encrypted all the same, so what comes back is not checked, only that this is allowed.
        // The rewrite makes the file longer, so it is also read by rebuilding its table.
        string text = Encoding.Latin1.GetString(Rewritten(asset, "/StmF /StdCF", "/StmF /Identity"));
        True(text.Contains("/StrF /StdCF"), $"{asset} names a filter for its strings");
        byte[] data = Encoding.Latin1.GetBytes(text.Replace("/StrF /StdCF", "/StrF /Identity"));
        Throws<PdfPasswordException>(() => PdfDocument.Open(data, "nope"));
        True(PdfDocument.Open(data, "owner").Security.WasEncrypted, asset + ": opens, and is known to be encrypted");
    }

    [Theory]
    [InlineData("enc-rc4.pdf", "/Encrypt 31 0 R")]
    [InlineData("enc-aes128.pdf", "/Encrypt 31 0 R")]
    [InlineData("enc-aes256.pdf", "/Encrypt 32 0 R")]
    public static void AFileWhoseEncryptionDictionaryCannotBeFoundIsRejected(string asset, string entry)
    {
        // The file says it is encrypted and points at an object that is not there. Reading on as if it were plain
        // would hand out noise.
        var data = Rewritten(asset, entry, "/Encrypt 99 0 R");
        foreach (var password in new[] { "", "owner" })
        {
            var refused = Assert.Throws<PdfFormatException>(() => PdfDocument.Open(data, password));
            Assert.Contains("encryption dictionary", refused.Message);
        }
    }

    [Theory]
    [InlineData("enc-rc4.pdf")]
    [InlineData("enc-aes128.pdf")]
    [InlineData("enc-aes256.pdf")]
    public static void AProtectedFileThatHasToBeRebuiltStillNeedsItsPassword(string asset)
    {
        var data = WithoutStartXref(File.ReadAllBytes(Asset(asset)));
        Throws<PdfPasswordException>(() => PdfDocument.Open(data));
        Throws<PdfPasswordException>(() => PdfDocument.Open(data, "nope"));
        var doc = PdfDocument.Open(data, "owner");
        True(doc.Security.WasEncrypted && doc.Security.HasOwnerAccess, asset + ": still known to be encrypted");
        True(ContentOf(doc.Pages[0]).Contains("Name:"), asset + ": streams decrypted");
        Equal(3, doc.Form.Fields.Count, asset + ": strings decrypted");
    }

    /// <summary>The file up to, and not including, the last place this text is found: its end is cut off.</summary>
    private static byte[] CutOffBefore(string asset, string marker)
    {
        string text = Encoding.Latin1.GetString(File.ReadAllBytes(Asset(asset)));
        int at = text.LastIndexOf(marker, StringComparison.Ordinal);
        True(at > 0, $"{asset} contains the marker");
        return Encoding.Latin1.GetBytes(text[..(at + 1)]);
    }

    // A file that was cut short has lost its trailer, which is where it says that it is encrypted. Until NUXPDF-21
    // such a file opened as unencrypted, with noise for its content.
    [Theory]
    [InlineData("enc-rc4.pdf")]
    [InlineData("enc-aes128.pdf")]
    public static void AProtectedFileThatLostItsEndIsRejectedWhenItsKeyNeededTheEnd(string asset)
    {
        // The older algorithms make the key from the file identifier, which was in the trailer.
        byte[] cut = CutOffBefore(asset, "\nxref\n");
        foreach (var password in new[] { "", "user", "owner" })
        {
            var refused = Assert.Throws<PdfFormatException>(() => PdfDocument.Open(cut, password));
            Assert.Contains("is encrypted", refused.Message);
        }
    }

    [Fact]
    public static void AProtectedFileThatLostItsEndStillNeedsItsPassword()
    {
        // AES-256 does not use the file identifier, so the file can still be read, with its password.
        byte[] cut = CutOffBefore("enc-aes256.pdf", "\n33 0 obj");
        Throws<PdfPasswordException>(() => PdfDocument.Open(cut));
        Throws<PdfPasswordException>(() => PdfDocument.Open(cut, "nope"));
        var doc = PdfDocument.Open(cut, "owner");
        True(doc.Security.WasEncrypted && doc.Security.HasOwnerAccess, "still known to be encrypted");
        Equal(2, doc.Pages.Count);
        True(ContentOf(doc.Pages[0]).Contains("Name:"), "streams decrypted");
    }

    [Fact]
    public static void APlainFileThatLostItsEndIsStillReadAsPlain()
    {
        // The other side of the rule: no encryption dictionary among the objects, so nothing to ask a password for.
        var doc = PdfDocument.Open(CutOffBefore("form.pdf", "\nxref\n"));
        True(!doc.Security.WasEncrypted, "not encrypted");
        True(ContentOf(doc.Pages[0]).Contains("Name:"), "content readable");
    }

    [Theory]
    [InlineData("enc-rc4.pdf", 31)]
    [InlineData("enc-aes128.pdf", 31)]
    public static void AProtectedFileWhoseEncryptionDictionaryIsMisplacedInTheTableStillOpens(string asset, int number)
    {
        // The table's entry for the encryption dictionary points into the file's first line. The reader finds the
        // object by rebuilding, in the middle of setting the encryption up.
        byte[] data = File.ReadAllBytes(Asset(asset));
        string text = Encoding.Latin1.GetString(data);
        int table = text.LastIndexOf("\nxref\n0 ", StringComparison.Ordinal);
        True(table > 0, asset + " has one cross-reference table that starts at object 0");
        int entry = text.IndexOf('\n', table + 6) + 1 + number * 20;
        Equal(" 00000 n \n", text.Substring(entry + 10, 10), asset + ": the entry is where it was expected");
        Encoding.ASCII.GetBytes("0000000009").CopyTo(data, entry);

        Throws<PdfPasswordException>(() => PdfDocument.Open(data));
        var doc = PdfDocument.Open(data, "owner");
        True(doc.Security.WasEncrypted && doc.Security.HasOwnerAccess, asset + ": still known to be encrypted");
        True(ContentOf(doc.Pages[0]).Contains("Name:"), asset + ": streams decrypted");
    }

    // ---- NUXPDF-24: the length of the key, for files that do not state it the usual way ----
    //
    // The key of a file protected with RC4 or AES-128 is cut to a length the encryption dictionary gives. A wrong
    // length gives a wrong key, and a wrong key reads as a wrong password. Until this was fixed, a file without the
    // top-level /Length got a 40 bit key whatever its version, so an AES-128 file that left it out, as it may, was
    // refused with the right password.
    //
    // Readers do not agree on the rule. pdftotext from Xpdf 4.06 takes the crypt filter's length, then the top-level
    // one, then 40 bits: it opens the file of the ticket, and refuses a version 4 file that states no length at all,
    // or one whose two lengths differ. That was seen by hand on each file below (13 December 2026) and no test repeats
    // it. NuxPdf tries each length a file may mean and lets the password check say which one is right, so it opens
    // all of them.

    private static void OpensWithEitherPasswordOnly(byte[] data, string what)
    {
        Throws<PdfPasswordException>(() => PdfDocument.Open(data));
        Throws<PdfPasswordException>(() => PdfDocument.Open(data, "nope"));
        var asUser = PdfDocument.Open(data, "user");
        True(asUser.Security.WasEncrypted && !asUser.Security.HasOwnerAccess, what + ": user access");
        Equal(3, asUser.Form.Fields.Count, what + ": content readable");
        var asOwner = PdfDocument.Open(data, "owner");
        True(asOwner.Security.HasOwnerAccess, what + ": owner access");
        True(ContentOf(asOwner.Pages[0]).Contains("Name:"), what + ": streams decrypted");
    }

    /// <summary>
    /// The same file with text in its encryption dictionary replaced. The dictionary is the last object of these
    /// files, so only the pointer to the cross-reference table has to move when the length changes.
    /// </summary>
    internal static byte[] WithEncryptionDictionary(string asset, string from, string to)
    {
        string text = Encoding.Latin1.GetString(File.ReadAllBytes(Asset(asset)));
        int at = text.IndexOf(from, StringComparison.Ordinal), xref = text.LastIndexOf("\nxref", StringComparison.Ordinal);
        True(at > 0 && text.IndexOf(from, at + 1, StringComparison.Ordinal) < 0, $"{asset} contains '{from}' once");
        True(xref > at && text.IndexOf(" obj", at, StringComparison.Ordinal) is var next && (next < 0 || next > xref), $"{asset}: '{from}' is in the last object");
        text = text[..at] + to + text[(at + from.Length)..];
        var pointer = System.Text.RegularExpressions.Regex.Match(text, @"startxref\s+(\d+)\s+%%EOF\s*$");
        True(pointer.Success, $"{asset} ends with a startxref");
        long moved = long.Parse(pointer.Groups[1].Value) + to.Length - from.Length;
        text = text[..pointer.Groups[1].Index] + moved + text[(pointer.Groups[1].Index + pointer.Groups[1].Length)..];
        var data = Encoding.Latin1.GetBytes(text);
        True(Encoding.Latin1.GetString(data, (int)moved, 4) == "xref", $"{asset}: the pointer still leads to the cross-reference table");
        return data;
    }

    [Theory]
    // The top-level /Length left out. This is the file of the code review's finding M1.
    [InlineData("/Filter /Standard /Length 128", "/Filter /Standard")]
    // A top-level /Length that cannot be meant: AES-128 has one key size.
    [InlineData("/Filter /Standard /Length 128", "/Filter /Standard /Length 40")]
    // No length anywhere.
    [InlineData("/CFM /AESV2 /Length 16 >> >> /Filter /Standard /Length 128", "/CFM /AESV2 >> >> /Filter /Standard")]
    // The crypt filter's length in bits, as some writers give it.
    [InlineData("/CFM /AESV2 /Length 16 >> >> /Filter /Standard /Length 128", "/CFM /AESV2 /Length 128 >> >> /Filter /Standard")]
    public static void AnAes128FileOpensHoweverItStatesItsKeyLength(string from, string to) =>
        OpensWithEitherPasswordOnly(WithEncryptionDictionary("enc-aes128.pdf", from, to), to);

    // enc-rc4.pdf is a version 2 file with a 128 bit key. With the default of encrypting metadata, revisions 3 and 4
    // make the key and check the passwords the same way, so naming a crypt filter and raising the version and the
    // revision turns it into a version 4 file that uses RC4, with the same passwords.
    private const string Rc4V2 = "/Filter /Standard /Length 128 /O", Rc4Tail = "/R 3 /U", Rc4End = "/V 2 >>";

    private static byte[] Rc4AsVersion4(string cryptFilterLength, string topLevelLength)
    {
        string text = Encoding.Latin1.GetString(WithEncryptionDictionary("enc-rc4.pdf", Rc4V2,
            $"/CF << /StdCF << /AuthEvent /DocOpen /CFM /V2{cryptFilterLength} >> >> /Filter /Standard{topLevelLength} /StmF /StdCF /StrF /StdCF /O"));
        foreach (string once in new[] { Rc4Tail, Rc4End })
            True(text.Split(once).Length == 2, $"enc-rc4.pdf contains '{once}' once");
        // These two have the same length as what they replace, so nothing moves.
        return Encoding.Latin1.GetBytes(text.Replace(Rc4Tail, "/R 4 /U").Replace(Rc4End, "/V 4 >>"));
    }

    [Theory]
    [InlineData(" /Length 16", "")]              // the crypt filter gives the length, in bytes
    [InlineData(" /Length 128", "")]             // the crypt filter gives it in bits
    [InlineData("", "")]                         // nobody gives it: 128 bits
    [InlineData("", " /Length 128")]             // only the top level gives it
    [InlineData(" /Length 5", " /Length 128")]   // the two disagree: the one that fits the password counts
    [InlineData(" /Length 5", "")]               // the one length stated is wrong: 128 bits is tried next
    public static void AVersion4FileThatUsesRc4OpensHoweverItStatesItsKeyLength(string cryptFilterLength, string topLevelLength) =>
        OpensWithEitherPasswordOnly(Rc4AsVersion4(cryptFilterLength, topLevelLength), $"crypt filter '{cryptFilterLength}', top level '{topLevelLength}'");

    [Fact]
    public static void AKeyLengthThatIsWrongIsStillAWrongPassword()
    {
        // Up to version 3 there is one place for the length and one default, and nothing has changed there. The key
        // of enc-rc4.pdf is 128 bits long. A version 2 file that says 40, or says nothing, has another key, and
        // neither password fits it. That is the documented failure, not a crash or noise.
        foreach (var data in new[]
        {
            Rewritten("enc-rc4.pdf", "/Standard /Length 128", "/Standard /Length  40"),
            Rewritten("enc-rc4.pdf", "/Standard /Length 128", "/Standard /Xength 128"),
        })
        {
            Throws<PdfPasswordException>(() => PdfDocument.Open(data, "user"));
            Throws<PdfPasswordException>(() => PdfDocument.Open(data, "owner"));
        }
    }

    [Theory]
    // revision 2 is always 40 bits
    [InlineData(1, 2, false, 0, 128, "5")]
    // up to version 3: the top-level length, with 40 bits as its default, and nothing else
    [InlineData(2, 3, false, 0, 128, "16")]
    [InlineData(2, 3, false, 0, 0, "5")]
    [InlineData(2, 3, false, 16, 0, "5")]
    [InlineData(2, 3, false, 0, 96, "12")]
    // AES-128: 128 bits, whatever is stated, also with a revision that does not go with it
    [InlineData(4, 2, true, 0, 0, "16")]
    [InlineData(4, 4, true, 0, 0, "16")]
    [InlineData(4, 4, true, 5, 40, "16")]
    // version 4 with RC4: the crypt filter's length in bytes or bits, then the top-level one, then 128 and 40 bits
    [InlineData(4, 4, false, 0, 0, "16,5")]
    [InlineData(4, 4, false, 16, 0, "16,5")]
    [InlineData(4, 4, false, 128, 0, "16,5")]
    [InlineData(4, 4, false, 0, 128, "16,5")]
    [InlineData(4, 4, false, 5, 128, "5,16")]
    [InlineData(4, 4, false, 9, 96, "9,12,16,5")]
    // a length no key can have is passed over
    [InlineData(4, 4, false, 3, 512, "16,5")]
    public static void TheKeyLengthsTriedFollowTheVersionAndWhatTheFileStates(int v, int r, bool aes, int cryptFilterLength, int topLevelLength, string expected)
    {
        var enc = new PdfDictionary();
        var filter = new PdfDictionary();
        if (cryptFilterLength != 0) filter.Set("Length", (long)cryptFilterLength);
        var filters = new PdfDictionary();
        filters.Entries["StdCF"] = filter;
        enc.Entries["CF"] = filters;
        enc.Set("StmF", "StdCF");
        enc.Set("StrF", "StdCF");
        if (topLevelLength != 0) enc.Set("Length", (long)topLevelLength);
        Assert.Equal(expected, string.Join(",", NuxPdf.Decryptor.KeyLengths(enc, v, r, aes)));
    }

    // ---- NUXPDF-55: the AES-256 password hash (ISO 32000-2, algorithm 2.B) ----
    //
    // The hash runs 64 rounds and then goes on until the last byte of a round's output is no more than the number of
    // rounds done, less 32. About 1 hash in 38 stops with that byte exactly on the edge, and a reader that counts the
    // rounds one too few carries on where every other reader stops. A protected file has four such hashes: one that
    // says whether the user password is right, one that unlocks the file's key with it, and the same two for the
    // owner password.
    //
    // The two sample files were protected by NuxPdf, with the passwords "user" and "owner", and picked because their
    // hashes stop on the edge: both "is the password right" hashes in one file, both "unlock the key" hashes in the
    // other. pdftotext from Xpdf 4.06 opened each with either password and refused a wrong one (12 December 2026).

    private const string EdgeChecks = "enc-aes256-edge-checks.pdf", EdgeKeys = "enc-aes256-edge-keys.pdf";

    [Theory]
    [InlineData(EdgeChecks)]
    [InlineData(EdgeKeys)]
    public static void AFileWhosePasswordHashesStopOnTheEdgeOpensWithEitherPassword(string asset)
    {
        var asUser = PdfDocument.Open(Asset(asset), "user");
        Assert.True(asUser.Security.WasEncrypted);
        Assert.False(asUser.Security.HasOwnerAccess);
        Assert.Contains("Edge case sample", ContentOf(asUser.Pages[0]));

        var asOwner = PdfDocument.Open(Asset(asset), "owner");
        Assert.True(asOwner.Security.HasOwnerAccess);
        Assert.Contains("Edge case sample", ContentOf(asOwner.Pages[0]));

        Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(Asset(asset), "nope"));
        Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(Asset(asset)));
    }

    [Theory]
    [InlineData(EdgeChecks, true, false)]
    [InlineData(EdgeKeys, false, true)]
    public static void TheSampleFilesFollowTheStandardAndStopOnTheEdge(string asset, bool checksOnTheEdge, bool keysOnTheEdge)
    {
        // Read the values as text, not with NuxPdf: this test is about the file, not about NuxPdf's reader.
        string file = Encoding.Latin1.GetString(File.ReadAllBytes(Asset(asset)));
        byte[] Entry(string name)
        {
            var found = Regex.Matches(file, "/" + name + @"\s*<([0-9A-Fa-f]+)>");
            Assert.True(found.Count == 1, $"{asset} has {found.Count} /{name} entries written as hex.");
            return Convert.FromHexString(found[0].Groups[1].Value);
        }

        var edges = AssertFollowsTheStandard("user", "owner", Entry("O"), Entry("U"), Entry("OE"), Entry("UE"), Entry("Perms"));

        Assert.Equal((checksOnTheEdge, keysOnTheEdge, checksOnTheEdge, keysOnTheEdge), edges);
    }

    [Fact]
    public static void WhatNuxPdfWritesForAPasswordIsWhatTheStandardGives()
    {
        // The salts are random, so how many hashes stop on the edge differs from run to run. Go on until enough of
        // them have: at least 100 password pairs and at least 5 hashes on the edge, which takes about 100 pairs.
        const int enoughPairs = 100, enoughOnTheEdge = 5, giveUpAfter = 5000;
        int pairs = 0, onTheEdge = 0;
        while (pairs < enoughPairs || onTheEdge < enoughOnTheEdge)
        {
            Assert.True(pairs < giveUpAfter, $"Only {onTheEdge} of {pairs * 4} hashes stopped on the edge; about 1 in 38 should.");
            string user = "user " + pairs, owner = "owner " + pairs;
            var written = new Encryptor(user, owner, PdfPermissions.Print).Dictionary;
            byte[] Entry(string name) => Assert.IsType<PdfString>(written.Get(name)).Bytes;

            var (userCheck, userKey, ownerCheck, ownerKey) =
                AssertFollowsTheStandard(user, owner, Entry("O"), Entry("U"), Entry("OE"), Entry("UE"), Entry("Perms"));
            onTheEdge += new[] { userCheck, userKey, ownerCheck, ownerKey }.Count(edge => edge);
            pairs++;
        }
    }

    /// <summary>
    /// Checks the five values an AES-256 encryption dictionary holds for its two passwords against
    /// <see cref="StandardHash"/>: both check values, that both passwords unlock the same file key, and that this key
    /// decrypts /Perms. Returns which of the four hashes stopped on the edge.
    /// </summary>
    private static (bool UserCheck, bool UserKey, bool OwnerCheck, bool OwnerKey) AssertFollowsTheStandard(
        string user, string owner, byte[] o, byte[] u, byte[] oe, byte[] ue, byte[] perms)
    {
        Assert.Equal((48, 48, 32, 32, 16), (o.Length, u.Length, oe.Length, ue.Length, perms.Length));
        // Each of /U and /O is a 32-byte check value, an 8-byte salt for it, and an 8-byte salt for the key.
        Assert.Equal(u[..32], StandardHash(user, u[32..40], [], out bool userCheck));
        Assert.Equal(o[..32], StandardHash(owner, o[32..40], u, out bool ownerCheck));

        byte[] keyFromUser = Unwrap(StandardHash(user, u[40..48], [], out bool userKey), ue);
        byte[] keyFromOwner = Unwrap(StandardHash(owner, o[40..48], u, out bool ownerKey), oe);
        Assert.Equal(keyFromUser, keyFromOwner);

        using var aes = Aes.Create();
        aes.Key = keyFromUser;
        Assert.Equal("adb", Encoding.ASCII.GetString(aes.DecryptEcb(perms, PaddingMode.None), 9, 3));
        return (userCheck, userKey, ownerCheck, ownerKey);

        static byte[] Unwrap(byte[] with, byte[] wrappedKey)
        {
            using var aes = Aes.Create();
            aes.Key = with;
            return aes.DecryptCbc(wrappedKey, new byte[16], PaddingMode.None);
        }
    }

    /// <summary>
    /// ISO 32000-2, algorithm 2.B, written step by step from the standard's wording and kept apart from the
    /// library's own code. It is still this project's reading of the standard. What shows the reading is right is
    /// <see cref="TheSampleFilesFollowTheStandardAndStopOnTheEdge"/>, which holds it to two files that other
    /// readers open.
    /// </summary>
    /// <param name="userKey">The 48 bytes of /U when hashing the owner password; empty for the user password.</param>
    /// <param name="stoppedOnTheEdge">Whether the last byte was exactly the round number less 32 when it stopped.</param>
    internal static byte[] StandardHash(string password, byte[] salt, byte[] userKey, out bool stoppedOnTheEdge)
    {
        byte[] pw = Encoding.UTF8.GetBytes(password);
        byte[] k = SHA256.HashData([.. pw, .. salt, .. userKey]);
        int round = 0;
        byte last;
        do
        {
            // a) 64 repetitions of the password, K and the user key.
            byte[] once = [.. pw, .. k, .. userKey];
            byte[] k1 = [.. Enumerable.Repeat(once, 64).SelectMany(bytes => bytes)];
            // b) AES-128, CBC, no padding: the key is the first 16 bytes of K, the initialisation vector the next 16.
            byte[] e;
            using (var aes = Aes.Create())
            {
                aes.Key = k[..16];
                e = aes.EncryptCbc(k1, k[16..32], PaddingMode.None);
            }
            // c) The first 16 bytes of E, as a big-endian number, modulo 3 choose the hash. d) K is that hash of E.
            int choice = (int)(new BigInteger(e.AsSpan(0, 16), isUnsigned: true, isBigEndian: true) % 3);
            k = choice switch { 0 => SHA256.HashData(e), 1 => SHA384.HashData(e), _ => SHA512.HashData(e) };
            round++;
            last = e[^1];
            // e) and f) At least 64 rounds, then on until the last byte of E is no more than the round number less 32.
        }
        while (round < 64 || last > round - 32);
        stoppedOnTheEdge = last == round - 32;
        return k[..32];
    }
}
