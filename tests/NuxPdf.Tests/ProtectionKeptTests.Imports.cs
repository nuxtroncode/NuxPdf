using NuxPdf;
using Xunit;
using static ProtectionKeptTests;
using static TestSupport;

/// <summary>
/// NUXPDF-81. Pages of a protected file are not saved unprotected until the developer decides. Protection belongs to
/// the document that is saved, never to pages. Pages come under the protection of a document whose protection was
/// set with Encrypt, and of a document opened protected unless they come from a file protected with other passwords.
/// Otherwise, and in a document without protection, saving throws until Encrypt or RemoveEncryption is called.
/// </summary>
public static class ProtectionKeptImportTests
{
    private const string Asked = "Pages of a protected file were imported into this document, and nothing says how the result is to be protected. Call Security.Encrypt(...) to protect it with passwords of your choice, or Security.RemoveEncryption() to save it without protection.";
    private const string PlainText = "Plain page text", NewUser = "new-user", NewOwner = "new-owner", TheirUser = "their-user", TheirOwner = "their-owner";

    // The independent reader takes seconds a file: it checks two kinds, one of each family.
    private static readonly string[] ReaderKinds = ["RC4 128", "AES-256, revision 6"];

    /// <summary>A file of one page with no protection, opened.</summary>
    private static PdfDocument Plain(string text = PlainText)
    {
        var doc = new PdfDocument();
        doc.AddPage().Graphics.DrawString(text, new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 50, 50);
        return PdfDocument.Open(doc.ToArray());
    }

    /// <summary>The source of these tests, protected with the passwords of their own, opened with the owner's.</summary>
    private static PdfDocument Theirs(Kind kind) => PdfDocument.Open(Protected(kind, new Options(User: TheirUser, Owner: TheirOwner)), TheirOwner);

    private static void AssertAsked(PdfDocument doc, string what)
    {
        var refused = Assert.Throws<InvalidOperationException>(() => doc.ToArray());
        Equal(Asked, refused.Message, what + ": the message");
    }

    /// <summary>A saved file, the text the independent reader is to find in it, the passwords that open it and some that do not.</summary>
    private sealed record Reading(byte[] Pdf, string Text, string[] Opens, string[] Not, string What);

    /// <summary>
    /// NuxPdf opens the file with each password of <paramref name="opens"/> ("" for none) and with none of
    /// <paramref name="not"/>, and finds the protected page among the pages. Returns what the independent reader is to check.
    /// </summary>
    private static Reading AssertOpens(byte[] pdf, string what, string text, string[] opens, string[] not)
    {
        TestOutput.Record(pdf, opens[^1]);   // for the check of saved files in CI; the last one is the owner's
        foreach (string password in opens)
        {
            var doc = PdfDocument.Open(pdf, new PdfOpenOptions { Password = password, Strict = true });
            Equal(password.Length > 0, doc.Security.WasEncrypted, $"{what}, '{password}': protected");
            True(doc.Pages.Any(page => ContentOf(page).Contains($"({Text})")), $"{what}, '{password}': the page of the protected file");
            Assert.Empty(doc.Warnings);
        }
        foreach (string password in not) Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(pdf, password));
        if (opens is not [""]) False(Holds(pdf, Text), what + ": the page of the protected file can be read in the saved file");
        return new Reading(pdf, text, opens, not, what);
    }

    /// <summary>The independent reader opens each file with the passwords that open it, and with no other. Last in a test: it skips where there is no reader.</summary>
    private static void ReadWithAnother(List<Reading> readings)
    {
        foreach (var (pdf, text, opens, not, what) in readings)
        {
            foreach (string password in opens) Equal(text, IndependentReader.TextOf(pdf, password), $"{what}, '{password}': the independent reader");
            foreach (string password in not) Assert.Throws<IndependentReaderException>(() => IndependentReader.TextOf(pdf, password));
        }
    }

    // ---- E 13: a target with no protection ---------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(KindNames), MemberType = typeof(ProtectionKeptTests))]
    public static void PagesOfAProtectedFileAreNotSavedUnprotectedUntilTheDeveloperDecides(string name)
    {
        var kind = KindNamed(name);
        byte[] source = Protected(kind);
        var targets = new (string What, Func<PdfDocument> Make, string Text)[]
        {
            ("a new document", () => { var doc = new PdfDocument(); doc.ImportPages(PdfDocument.Open(source, Owner)); return doc; }, Text),
            ("a merge", () => PdfDocument.Merge(PdfDocument.Open(source, Owner), Plain()), Text + " " + PlainText),
            ("a file that was not protected", () => { var doc = Plain(); doc.ImportPages(PdfDocument.Open(source, Owner)); return doc; }, PlainText + " " + Text),
        };
        var readings = new List<Reading>();
        foreach (var (what, make, text) in targets)
        {
            string how = $"{name}, {what}";
            var doc = make();
            False(doc.Security.WillEncrypt, how + ": not to be encrypted");
            AssertAsked(doc, how);
            AssertAsked(doc, how + ", asked twice");

            // Copying allowed: a reader gives no text to the user password of a file that forbids it.
            doc.Security.Encrypt(NewUser, NewOwner, PdfPermissions.Print | PdfPermissions.CopyContent);
            var encrypted = AssertOpens(doc.ToArray(), how + ", Encrypt", text, [NewUser, NewOwner], [User, Owner, ""]);
            Equal(PdfEncryptionAlgorithm.Aes256, PdfDocument.Open(encrypted.Pdf, NewOwner).Security.Algorithm, how + ": AES-256");

            var other = make();
            other.Security.RemoveEncryption();
            var plain = AssertOpens(other.ToArray(), how + ", RemoveEncryption", text, [""], []);
            if (ReaderKinds.Contains(name)) readings.AddRange([encrypted, plain]);
        }
        ReadWithAnother(readings);
    }

    // ---- E 14: a target protected with other passwords ---------------------------------------------------------------

    [Theory]
    [InlineData("RC4 128", "AES-256, revision 6")]
    [InlineData("AES-256, revision 6", "RC4 40")]
    [InlineData("AES-128", "AES-128")]
    [InlineData("AES-256, revision 5", "AES-256, revision 6")]
    public static void PagesOfAnotherProtectedFileDoNotComeUnderTheTargetsProtectionUntilTheDeveloperDecides(string targetKind, string sourceKind)
    {
        byte[] target = Protected(KindNamed(targetKind));
        PdfDocument Make()
        {
            var doc = PdfDocument.Open(target, Owner);
            doc.ImportPages(Theirs(KindNamed(sourceKind)));
            return doc;
        }
        string how = $"{sourceKind} into {targetKind}";
        var doc = Make();
        True(doc.Security.WillEncrypt, how + ": the target keeps its protection");
        AssertAsked(doc, how);
        var readings = new List<Reading>();

        doc.Security.Encrypt(NewUser, NewOwner);
        readings.Add(AssertOpens(doc.ToArray(), how + ", Encrypt", Text + " " + Text, [NewUser, NewOwner], [User, Owner, TheirUser, TheirOwner, ""]));
        var other = Make();
        other.Security.RemoveEncryption();
        readings.Add(AssertOpens(other.ToArray(), how + ", RemoveEncryption", Text + " " + Text, [""], []));
        if (targetKind == "RC4 128" || targetKind == "AES-256, revision 6") ReadWithAnother(readings);
    }

    // ---- E 15: a target protected, pages that are not, or that are under its own protection ------------------------

    [Theory]
    [MemberData(nameof(KindNames), MemberType = typeof(ProtectionKeptTests))]
    public static void PagesOfAnOpenFileOrOfTheSameFileComeUnderTheProtectionOfTheTargetWithoutADecision(string name)
    {
        byte[] original = Protected(KindNamed(name));
        var readings = new List<Reading>();
        // A file that was not protected; and the same file, opened a second time.
        foreach (var (what, source, text) in new[] { ("an open file", Plain(), Text + " " + PlainText), ("the same file opened twice", PdfDocument.Open(original, Owner), Text + " " + Text) })
        {
            var doc = PdfDocument.Open(original, Owner);
            doc.ImportPages(source);
            byte[] saved = doc.ToArray();
            AssertKept(original, saved, $"{name}, {what}");
            False(Holds(saved, PlainText), $"{name}, {what}: the imported page can be read in the saved file");
            readings.Add(AssertOpens(saved, $"{name}, {what}", text, [User, Owner], ["", TheirOwner]));
        }
        if (ReaderKinds.Contains(name)) ReadWithAnother(readings);
    }

    // ---- each of the two calls, before the import and after it -------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void EachOfTheTwoCallsLiftsTheRefusalWhenItIsMadeBeforeTheImportOrAfterIt(bool before)
    {
        var kind = KindNamed("AES-128");
        foreach (bool protectedTarget in new[] { false, true })
        {
            PdfDocument Target() => protectedTarget ? PdfDocument.Open(Protected(KindNamed("RC4 40")), Owner) : new PdfDocument();
            string how = $"{(protectedTarget ? "a protected target" : "a new document")}, the call made {(before ? "before" : "after")} the import";

            var encrypted = Target();
            if (before) encrypted.Security.Encrypt(NewUser, NewOwner);
            encrypted.ImportPages(Theirs(kind));
            if (!before) encrypted.Security.Encrypt(NewUser, NewOwner);
            // A second import after the call is decided as well.
            encrypted.ImportPages(Theirs(kind));
            AssertOpens(encrypted.ToArray(), how + ", Encrypt", "", [NewUser, NewOwner], [User, Owner, TheirUser, TheirOwner, ""]);

            var removed = Target();
            if (before) removed.Security.RemoveEncryption();
            removed.ImportPages(Theirs(kind));
            if (!before) removed.Security.RemoveEncryption();
            removed.ImportPages(Theirs(kind));
            AssertOpens(removed.ToArray(), how + ", RemoveEncryption", "", [""], []);
        }
    }

    [Fact]
    public static void TheLastCallDecides()
    {
        var doc = new PdfDocument();
        doc.ImportPages(Theirs(KindNamed("AES-128")));
        doc.Security.Encrypt(NewUser, NewOwner);
        doc.Security.RemoveEncryption();
        AssertOpens(doc.ToArray(), "Encrypt, then RemoveEncryption", "", [""], []);
        doc.Security.Encrypt(NewUser, NewOwner);
        AssertOpens(doc.ToArray(), "and Encrypt again", "", [NewUser, NewOwner], [TheirOwner, ""]);
    }

    // ---- E 17 and the sources --------------------------------------------------------------------------------------

    [Fact]
    public static void PagesOfAProtectedFileThatWereImportedAndRemovedStillAskForADecision()
    {
        // Objects the pages shared with others may still be in the document.
        var doc = Plain();
        doc.ImportPages(Theirs(KindNamed("AES-128")));
        doc.RemovePage(1);
        Equal(1, doc.Pages.Count, "the page was removed");
        AssertAsked(doc, "the removed import");
        doc.Security.RemoveEncryption();
        False(PdfDocument.Open(doc.ToArray()).Security.WasEncrypted, "saved without protection once asked");

        // Importing nothing brings no page.
        var none = new PdfDocument();
        none.ImportPages(Theirs(KindNamed("AES-128")), start: 1, count: 0);
        none.AddPage();
        False(PdfDocument.Open(none.ToArray()).Security.WasEncrypted, "no page imported: nothing to decide");
    }

    [Fact]
    public static void ASourceWhoseProtectionWasRemovedCountsAsUnprotected()
    {
        var source = Theirs(KindNamed("AES-256, revision 6"));
        source.Security.RemoveEncryption();
        var plain = PdfDocument.Merge(source, Plain());
        AssertOpens(plain.ToArray(), "a merge", "", [""], []);
        var target = PdfDocument.Open(Protected(KindNamed("RC4 128")), Owner);
        target.ImportPages(source);
        AssertOpens(target.ToArray(), "into a protected file", "", [User, Owner], [TheirOwner, TheirUser, ""]);
    }

    [Fact]
    public static void ADocumentThatHoldsPagesOfAProtectedFileHandsTheQuestionOnWithThem()
    {
        var kind = KindNamed("AES-128");
        var between = new PdfDocument();
        between.ImportPages(Theirs(kind));
        // Into a new document, and into a file protected with other passwords.
        AssertAsked(PdfDocument.Merge(between), "a merge of a document that asks");
        var target = PdfDocument.Open(Protected(KindNamed("RC4 128")), Owner);
        target.ImportPages(between);
        AssertAsked(target, "a protected file");
        // Into the file the pages came from, opened again: they are under its protection.
        var home = Theirs(kind);
        home.ImportPages(between);
        AssertOpens(home.ToArray(), "back into their own file", "", [TheirUser, TheirOwner], [""]);
        // Once the document in between decided, its pages are as it decided.
        between.Security.RemoveEncryption();
        AssertOpens(PdfDocument.Merge(between).ToArray(), "after RemoveEncryption", "", [""], []);

        // A document protected with Encrypt is protected with passwords of its own.
        var encrypted = Plain();
        encrypted.Security.Encrypt(NewUser, NewOwner);
        AssertAsked(PdfDocument.Merge(encrypted), "a merge of a document with Encrypt");
        var opened = PdfDocument.Open(Protected(kind), Owner);
        opened.Security.Encrypt(NewUser, NewOwner);
        var into = PdfDocument.Open(Protected(kind), Owner);
        into.ImportPages(opened);
        AssertAsked(into, "the same file, its protection replaced");
    }

    [Theory]
    [MemberData(nameof(KindNames), MemberType = typeof(ProtectionKeptTests))]
    public static void ASourceOpenedWithOnlyItsUserPasswordIsStillRefused(string name)
    {
        var source = PdfDocument.Open(Protected(KindNamed(name)), User);
        foreach (var target in new[] { new PdfDocument(), PdfDocument.Open(Protected(KindNamed(name)), Owner) })
            Assert.Contains("opened without its owner password", Assert.Throws<PdfPasswordException>(() => target.ImportPages(source)).Message);
        Assert.Contains("opened without its owner password", Assert.Throws<PdfPasswordException>(() => PdfDocument.Merge(Plain(), source)).Message);
    }

    // ---- merges ------------------------------------------------------------------------------------------------------

    [Fact]
    public static void AMergeAsksWhenAnyOfItsFilesIsProtected()
    {
        var kind = KindNamed("AES-256, revision 6");
        byte[] file = Protected(kind);
        var merges = new (string What, Func<PdfDocument> Make)[]
        {
            ("two files with other passwords", () => PdfDocument.Merge(PdfDocument.Open(file, Owner), Theirs(KindNamed("RC4 128")))),
            ("the same file twice", () => PdfDocument.Merge(PdfDocument.Open(file, Owner), PdfDocument.Open(file, Owner))),
            ("one document twice", () => { var doc = PdfDocument.Open(file, Owner); return PdfDocument.Merge(doc, doc); }),
            ("a protected file and a plain one", () => PdfDocument.Merge(Plain(), PdfDocument.Open(file, Owner))),
        };
        foreach (var (what, make) in merges)
        {
            AssertAsked(make(), what);
            var merged = make();
            merged.Security.Encrypt(NewUser, NewOwner);
            AssertOpens(merged.ToArray(), what, "", [NewUser, NewOwner], [User, Owner, TheirOwner, ""]);
        }
        var plain = PdfDocument.Merge(Plain(), Plain("Other text"));
        False(PdfDocument.Open(plain.ToArray()).Security.WasEncrypted, "two plain files: saved as before");
    }

    // ---- every way of saving ---------------------------------------------------------------------------------------

    [Fact]
    public static async Task EverySavePathRefusesAlikeAndWritesNothing()
    {
        var doc = new PdfDocument();
        doc.ImportPages(Theirs(KindNamed("AES-128")));
        string folder = Path.Combine(Path.GetTempPath(), "nuxpdf-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string old = Path.Combine(folder, "old.pdf"), absent = Path.Combine(folder, "absent.pdf");
            byte[] before = Plain().ToArray();
            File.WriteAllBytes(old, before);
            using var stream = new MemoryStream();
            stream.Write("before"u8);
            var token = TestContext.Current.CancellationToken;
            var calls = new (string What, Func<Task> Call)[]
            {
                ("ToArray", () => Task.FromResult(doc.ToArray())),
                ("Save(stream)", () => { doc.Save(stream); return Task.CompletedTask; }),
                ("Save(path) over a file", () => { doc.Save(old); return Task.CompletedTask; }),
                ("Save(path) to a new file", () => { doc.Save(absent); return Task.CompletedTask; }),
                ("SaveAsync(stream)", () => doc.SaveAsync(stream, token)),
                ("SaveAsync(path) over a file", () => doc.SaveAsync(old, token)),
                ("SaveAsync(path) to a new file", () => doc.SaveAsync(absent, token)),
            };
            foreach (var (what, call) in calls)
            {
                var refused = await Assert.ThrowsAsync<InvalidOperationException>(call);
                Equal(Asked, refused.Message, what);
                Assert.Equal("before"u8.ToArray(), stream.ToArray());
                Assert.Equal(before, File.ReadAllBytes(old));
                // No new file, and no temporary file left behind.
                Equal("old.pdf", string.Join(", ", Directory.GetFiles(folder).Select(Path.GetFileName)), what + ": the files in the folder");
            }
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    // ---- what counts as the same protection ------------------------------------------------------------------------

    /// <summary>Imports the pages of <paramref name="source"/> into <paramref name="target"/>, both opened with the owner password.</summary>
    private static PdfDocument Into(byte[] target, byte[] source)
    {
        var doc = PdfDocument.Open(target, Owner);
        doc.ImportPages(PdfDocument.Open(source, Owner));
        return doc;
    }

    [Theory]
    [InlineData("RC4 128, version 4")]
    [InlineData("AES-128")]
    [InlineData("AES-256, revision 5")]
    [InlineData("AES-256, revision 6")]
    public static void ATargetWithTheSamePasswordsThatLeavesItsStreamsInTheClearAsks(string name)
    {
        // The password entries are the same; the target writes its streams in the clear, the source's are encrypted.
        var kind = KindNamed(name);
        byte[] target = Protected(kind, new Options(EncryptStreams: false)), source = Protected(kind);
        AssertAsked(Into(target, source), name);
        // And a target that leaves its metadata readable (under AES-256 its password entries do not change for it).
        AssertAsked(Into(Protected(kind, new Options(EncryptMetadata: false)), source), name + ", metadata readable");
        var doc = Into(target, source);
        doc.Security.Encrypt(NewUser, NewOwner);
        AssertOpens(doc.ToArray(), name + ", Encrypt", "", [NewUser, NewOwner], [User, Owner, ""]);
    }

    [Theory]
    [InlineData("RC4 128, version 4", "AES-128")]
    [InlineData("AES-128", "RC4 128, version 4")]
    public static void ATargetWithTheSamePasswordsAndAnotherAlgorithmAsks(string targetKind, string sourceKind)
    {
        AssertAsked(Into(Protected(KindNamed(targetKind)), Protected(KindNamed(sourceKind))), $"{sourceKind} into {targetKind}");
    }

    [Theory]
    [InlineData("AES-256, revision 5")]
    [InlineData("AES-256, revision 6")]
    public static void ATargetWhosePermissionsAloneDifferAsks(string name)
    {
        // Under AES-256 the password entries do not depend on /P: the same file, protected with print taken away.
        int p = unchecked((int)0xFFFFF0C0) | (int)Allowed, fewer = p & ~(int)PdfPermissions.Print;
        byte[] source = Protected(KindNamed(name)), target = Protected(KindNamed(name), new Options(P: fewer));
        foreach (string entry in new[] { "O", "U", "OE", "UE" }) Assert.Equal(Entry(Protection(source).Encryption, entry), Entry(Protection(target).Encryption, entry));
        Equal(PdfPermissions.CopyContent, PdfDocument.Open(target, Owner).Security.Permissions, name + ": the target's permissions");
        AssertAsked(Into(target, source), name);
        AssertOpens(Into(source, source).ToArray(), name + ", the same file", "", [User, Owner], [""]);
    }

    /// <summary>The file with its /O, or /U, written in another way, or replaced.</summary>
    internal static byte[] WithEntry(byte[] pdf, string name, Func<byte[], string> write)
    {
        string text = System.Text.Encoding.Latin1.GetString(pdf);
        var entry = System.Text.RegularExpressions.Regex.Match(text, $"/{name} <([0-9A-F]+)>");
        True(entry.Success, $"the file has /{name}");
        return System.Text.Encoding.Latin1.GetBytes(text.Replace(entry.Value, $"/{name} " + write(Convert.FromHexString(entry.Groups[1].Value))));
    }

    /// <summary>The file with its /O an indirect object, number 9, placed before the cross-reference table.</summary>
    private static byte[] IndirectOwnerEntry(byte[] pdf)
    {
        string hex = "";
        string text = System.Text.Encoding.Latin1.GetString(WithEntry(pdf, "O", bytes => { hex = RawPdf.Hex(bytes); return "9 0 R"; }));
        int at = text.LastIndexOf("\nxref\n", StringComparison.Ordinal) + 1;
        return System.Text.Encoding.Latin1.GetBytes(text[..at] + $"9 0 obj\n{hex}\nendobj\n" + text[at..]);
    }

    [Theory]
    [InlineData("RC4 128")]
    [InlineData("AES-256, revision 6")]
    public static void PasswordEntriesAreComparedByTheirBytes(string name)
    {
        byte[] file = Protected(KindNamed(name));
        // The same bytes, written as a literal string or as an indirect object: the same protection.
        foreach (var (what, same) in new[] { ("a literal string", WithEntry(file, "O", RawPdf.Literal)), ("an indirect object", IndirectOwnerEntry(file)) })
        {
            AssertReadsRight(PdfDocument.Open(same, Owner), what);
            AssertOpens(Into(file, same).ToArray(), $"{name}, /O as {what}", "", [User, Owner], [""]);
            AssertOpens(Into(same, file).ToArray(), $"{name}, /O as {what}, the other way", "", [User, Owner], [""]);
        }
        // One byte more, which the password check does not read: another protection.
        byte[] longer = WithEntry(file, "O", bytes => RawPdf.Hex([.. bytes, 0]));
        AssertReadsRight(PdfDocument.Open(longer, Owner), "a longer /O");
        AssertAsked(Into(file, longer), name + ", a longer /O");
        AssertAsked(Into(longer, file), name + ", a longer /O, the other way");
    }

    [Theory]
    [InlineData("RC4 128")]
    [InlineData("AES-256, revision 6")]
    public static void AFileWhosePasswordEntryIsMissingOrNotAStringIsNeverOpenedAndSoNeverTheSame(string name)
    {
        byte[] file = Protected(KindNamed(name));
        foreach (string entry in new[] { "O", "U" })
            foreach (var (what, damaged) in new[] { ("missing", WithEntry(file, entry, _ => "null")), ("a number", WithEntry(file, entry, _ => "12345")), ("empty", WithEntry(file, entry, _ => "<>")) })
                foreach (string password in new[] { Owner, User })
                {
                    // Damaged where it is read, or a password that does not fit: the two exceptions Open documents for it.
                    var refused = Assert.ThrowsAny<Exception>(() => PdfDocument.Open(damaged, password));
                    True(refused is PdfFormatException or PdfPasswordException, $"{name}, /{entry} {what}, '{password}': {refused.GetType().Name}");
                }
    }

    [Theory]
    [InlineData("RC4 128", true)]
    [InlineData("AES-128", true)]
    [InlineData("AES-256, revision 5", false)]
    [InlineData("AES-256, revision 6", false)]
    public static void ACopySavedAgainIsTheSameProtectionOnlyWhereItKeepsItsKey(string name, bool asked)
    {
        // RC4 and AES-128 get a new identifier and a new /U on each save; AES-256 keeps its key and its entries.
        byte[] file = Protected(KindNamed(name));
        byte[] copy = PdfDocument.Open(file, Owner).ToArray();
        var doc = Into(copy, file);
        if (asked) AssertAsked(doc, name);
        else AssertOpens(doc.ToArray(), name, "", [User, Owner], [""]);
    }

    [Fact]
    public static void AnImportThatFailsHalfWayLeavesTheTargetAsking()
    {
        // The content of the page names a crypt filter the file does not define: the import throws while it copies.
        var target = new PdfDocument();
        Assert.Throws<PdfNotSupportedException>(() => target.ImportPages(PdfDocument.Open(CryptFilterTests.AFileWithAStreamThatCannotBeRead(), "owner")));
        Equal(0, target.Pages.Count, "no page was added");
        target.AddPage();
        AssertAsked(target, "after an import that failed");
    }
}
