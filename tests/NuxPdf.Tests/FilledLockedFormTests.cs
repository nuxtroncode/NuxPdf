using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-142. Many forms are published so that everybody can open them and only the publisher can change them, and
/// permit filling in. A document opened from such a file without its owner password is saved when nothing but the
/// values of its fields was changed, by SetValue and SetChecked, and keeps the publisher's protection. Everything
/// else is refused, as every save of such a document was before, by whatever way it was done. The files are written
/// by hand, as those of <see cref="ProtectionKeptTests"/> are.
/// </summary>
public static class FilledLockedFormTests
{
    private const string Owner = "owner", Allowed = "permits filling in the form";
    private const PdfPermissions Fill = PdfPermissions.Print | PdfPermissions.FillForms;
    private const string Aes256 = "AES-256, revision 6", Rc4 = "RC4 128";

    /// <summary>What a test puts into the form of its file beyond the fields every file has.</summary>
    /// <param name="Acro">More entries of the form's dictionary.</param>
    /// <param name="Catalog">More entries of the catalog.</param>
    /// <param name="Sign">More entries of the signature field.</param>
    /// <param name="Name">More entries of the text field "name".</param>
    /// <param name="WholeXmp">The metadata is a packet that a save brings up to date; otherwise one that it leaves as it is, with a warning.</param>
    /// <param name="Objects">Objects 18 and up, each given what encrypts a string of it.</param>
    private sealed record Form(string Acro = "", string Catalog = "", string Sign = "", string Name = "", bool WholeXmp = false, params Func<Func<string, string>, string>[] Objects);

    /// <summary>
    /// A protected file with a form on its page: 8 the text field "name", 9 the check box "agree", 10 the radio group
    /// "pick" with its buttons 11 and 12, 13 the read-only text field "fixed", 14 and 15 the drawings of a box that is
    /// on and off, 16 the drop-down "colour", 17 the signature field "sign", which nobody has signed.
    /// </summary>
    private static byte[] Locked(string kind = Aes256, PdfPermissions allowed = Fill, string user = "", Form? form = null, bool encryptMetadata = true, bool certified = false, int? p = null)
    {
        var f = form ?? new Form();
        return ProtectionKeptTests.ProtectedWith(kind, p ?? unchecked((int)0xFFFFF0C0) | (int)allowed, user, encryptMetadata, certified, (text, data) =>
        {
            string Widget(int x, int y) => $"/Type /Annot /Subtype /Widget /Rect [{x} {y} {x + 100} {y + 16}] /P 3 0 R /F 4";
            string Box(int number, string on, int x) => $"<</Parent 10 0 R {Widget(x, 100)} /AS /Off /AP <</N <</{on} 14 0 R /Off 15 0 R>>>> /MK <</CA {text(number, "l")}>>>>";
            string Drawing(int number, string content) => RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 100 16]", data(number, Encoding.ASCII.GetBytes(content)));
            string[] more = [.. f.Objects.Select((made, i) => made(words => text(18 + i, words)))];
            // Of what a test adds, only a field is listed as one: a signature or the stream of an XFA form is not.
            string fields = string.Join(" ", Enumerable.Range(18, more.Length).Where(number => more[number - 18].Contains("/FT ")).Select(number => $"{number} 0 R"));
            return (
                $" /AcroForm <</Fields [8 0 R 9 0 R 10 0 R 13 0 R 16 0 R 17 0 R {fields}] /DA {text(1, "/F1 10 Tf 0 g")} /DR <</Font <</F1 4 0 R>>>>{f.Acro}>>{f.Catalog}",
                $" /Annots [8 0 R 9 0 R 11 0 R 12 0 R 13 0 R 16 0 R 17 0 R {fields}]",
                [
                    $"<</FT /Tx /T {text(8, "name")} /V {text(8, "as published")} {Widget(20, 150)}{f.Name}>>",
                    $"<</FT /Btn /T {text(9, "agree")} /V /Off /AS /Off {Widget(20, 125)} /AP <</N <</Yes 14 0 R /Off 15 0 R>>>>>>",
                    $"<</FT /Btn /Ff 32768 /T {text(10, "pick")} /V /Off /Kids [11 0 R 12 0 R]>>",
                    Box(11, "A", 20),
                    Box(12, "B", 140),
                    $"<</FT /Tx /Ff 1 /T {text(13, "fixed")} /V {text(13, "set by the publisher")} {Widget(20, 75)}>>",
                    Drawing(14, "0 0 16 16 re f"),
                    Drawing(15, "0 0 16 16 re S"),
                    $"<</FT /Ch /Ff 131072 /T {text(16, "colour")} /Opt [{text(16, "red")} {text(16, "green")}] /V {text(16, "red")} {Widget(20, 50)}>>",
                    $"<</FT /Sig /T {text(17, "sign")} {Widget(20, 25)}{f.Sign}>>",
                    .. more,
                ]);
        }, f.WholeXmp);
    }

    /// <summary>The warning of a value that is cut off (NUXPDF-146) is no repair of the file, also when it comes and goes.</summary>
    [Fact]
    public static void AFormWithAValueThatIsCutIsSavedAndSavedAgainAfterAShorterOne()
    {
        var doc = PdfDocument.Open(Locked());
        string text = "Ada Lovelace, Countess of Lovelace, London";
        doc.Form!["name"].SetValue(text);
        Equal(1, doc.Warnings.Count(warning => warning.Kind == PdfWarningKind.FieldValueCut), "warnings of the long value:");
        Equal(text, PdfDocument.Open(doc.ToArray()).Form!["name"].Value, "saved with the long value:");
        doc.Form["name"].SetValue("Ada Lovelace");
        Equal(0, doc.Warnings.Count(warning => warning.Kind == PdfWarningKind.FieldValueCut), "warnings of the short value:");
        Equal("Ada Lovelace", PdfDocument.Open(doc.ToArray()).Form!["name"].Value, "saved with the short value:");
    }

    /// <summary>Nor is that of a value the form does not allow (NUXPDF-158), and to read what it allows changes nothing.</summary>
    [Fact]
    public static void AFormWithAValueItDoesNotAllowIsSavedAndSavedAgainAfterOneThatItDoes()
    {
        var doc = PdfDocument.Open(Locked(form: new Form(Name: " /MaxLen 12")));
        int Warned() => doc.Warnings.Count(warning => warning.Kind == PdfWarningKind.FieldValueNotAllowed);
        Equal("red|green", string.Join("|", doc.Form!["colour"].Options));
        Equal(12, doc.Form["name"].MaxLength);
        Equal("as published", PdfDocument.Open(doc.ToArray()).Form!["name"].Value, "saved after reading:");
        doc.Form["colour"].SetValue("blue");
        doc.Form["name"].SetValue("Ada Lovelace, Countess");
        Equal(2, Warned(), "warnings:");
        Equal("blue", PdfDocument.Open(doc.ToArray()).Form!["colour"].Value, "saved with the values:");
        doc.Form["colour"].SetValue("green");
        doc.Form["name"].SetValue("Ada Lovelace");
        Equal(0, Warned(), "warnings of allowed values:");
        AssertFilled(Filled(PdfDocument.Open(doc.ToArray())), "saved with allowed values");
        // What the form allows cannot be changed: the save is refused as before.
        doc.Form["colour"].Dictionary.GetArray("Opt")!.Add(PdfString.FromText("blue"));
        doc.Form["colour"].SetValue("blue");
        Equal(0, Warned(), "an option that a program added:");
        Refusal(doc, "'colour'");
    }

    /// <summary>
    /// An option whose text is a stream is not unpacked, so that a damaged one does not count as a repair of the file: to
    /// read the options, and to set the drop-down or another field, leaves the form one that can be saved.
    /// </summary>
    [Theory]
    [InlineData("land", "a")]
    [InlineData("name", "Ada Lovelace")]
    public static void AFormWithADamagedStreamAmongItsOptionsIsSaved(string set, string value)
    {
        byte[] whole = FieldOptionTests.Deflated(Encoding.ASCII.GetBytes(string.Concat(Enumerable.Range(0, 500))));
        // Object 19 is a stream cut in half, encrypted as a string of it would be. Object 14 is a drawing.
        var form = new Form(Objects: [text => $"<</FT /Ch /Ff 131072 /T {text("land")} /Opt [{text("a")} 14 0 R 19 0 R] /Type /Annot /Subtype /Widget /Rect [20 5 120 21] /P 3 0 R /F 4>>",
            text => RawPdf.Stream("/Filter /FlateDecode", Convert.FromHexString(text(Encoding.Latin1.GetString(whole[..(whole.Length / 2)])).Trim('<', '>')))]);
        var doc = PdfDocument.Open(Locked(form: form));
        Equal("a", string.Join("|", doc.Form!["land"].Options));
        doc.Form[set].SetValue(value);
        Equal(value, PdfDocument.Open(doc.ToArray()).Form![set].Value, "saved:");
        Equal(0, doc.Warnings.Count(warning => warning.Kind != PdfWarningKind.MetadataNotUpdated), "warnings: " + string.Join(" ", doc.Warnings));
    }

    /// <summary>Sets one field of each kind, as a person filling in the form would.</summary>
    private static PdfDocument Filled(PdfDocument doc)
    {
        var form = doc.Form!;
        form["name"].SetValue("Ada Lovelace");
        form["agree"].SetChecked(true);
        form["pick"].SetValue("B");
        form["colour"].SetValue("green");
        return doc;
    }

    private static void AssertFilled(PdfDocument doc, string what)
    {
        var form = doc.Form!;
        Equal("Ada Lovelace", form["name"].Value, what + ": the text field");
        True(form["agree"].IsChecked, what + ": the check box");
        Equal("B", form["pick"].Value, what + ": the radio group");
        Equal("green", form["colour"].Value, what + ": the drop-down");
        Equal("set by the publisher", form["fixed"].Value, what + ": the read-only field");
        True(ContentOf(doc.Pages[0]).Contains("(Readable page text)"), what + ": the content of the page");
        Equal("A title nobody may read", doc.Info.Title, what + ": the title");
    }

    private static (PdfDictionary Encryption, byte[] Id, byte[] Key) Protection(byte[] pdf, string password)
    {
        var reader = new NuxPdf.IO.PdfReader(pdf, password);
        return (Assert.IsType<PdfDictionary>(reader.Trailer.Get("Encrypt")), Assert.IsType<PdfString>(reader.Trailer.GetArray("ID")![0]).Bytes, reader.Decryptor!.Key);
    }

    private static byte[] Entry(PdfDictionary encryption, string name) => Assert.IsType<PdfString>(encryption.Get(name)).Bytes;

    /// <summary>The refusal of a save, which has to say what is allowed and what was found.</summary>
    private static string Refusal(PdfDocument doc, params string[] says) => Refusal(typeof(PdfPasswordException), doc, says);

    private static string Refusal(Type type, PdfDocument doc, params string[] says)
    {
        string message = Assert.Throws(type, () => doc.ToArray()).Message;
        foreach (string part in says.Prepend("was opened without its owner password"))
            True(message.Contains(part, StringComparison.Ordinal), $"The refusal does not say '{part}': {message}");
        // Nothing is written, in whatever way it is saved.
        using var stream = new MemoryStream();
        Assert.Throws(type, () => doc.Save(stream));
        Equal(0L, stream.Length, "what a refused save wrote");
        return message;
    }

    // ---- the form is filled in and saved, and the publisher's protection stays ---------------------------------------

    [Theory]
    [MemberData(nameof(ProtectionKeptTests.KindNames), MemberType = typeof(ProtectionKeptTests))]
    public static void AFilledFormIsSavedUnderTheProtectionOfItsFile(string kind)
    {
        foreach (string user in new[] { "", "user" })
        {
            string what = $"{kind}, user password '{user}'";
            // Revision 2 has no permission to fill in alone: there it goes with annotating.
            byte[] original = Locked(kind, ProtectionKeptTests.RevisionOf(kind) == 2 ? PdfPermissions.Print | PdfPermissions.Annotate : Fill, user);
            var doc = PdfDocument.Open(original, user);
            False(doc.Security.HasOwnerAccess, what + ": opened without the owner password");
            byte[] saved = TestOutput.Record(Filled(doc).ToArray(), Owner);

            // Opened as before: by anyone, or with the user password, without the owner's rights; and by the owner.
            foreach (string password in new[] { user, Owner })
            {
                var again = PdfDocument.Open(saved, new PdfOpenOptions { Password = password, Strict = true });
                Equal(password == Owner, again.Security.HasOwnerAccess, $"{what}, opened with '{password}': owner access");
                Equal(doc.Security.Permissions, again.Security.Permissions, what + ": the permissions");
                Equal(doc.Security.Algorithm, again.Security.Algorithm, what + ": the algorithm");
                Equal(doc.Security.KeyLength, again.Security.KeyLength, what + ": the length of the key");
                AssertFilled(again, $"{what}, opened with '{password}'");
                Assert.Empty(again.Warnings);
            }
            Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(saved, "nope"));
            if (user.Length > 0) Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(saved));

            // The entries the passwords are checked against. AES-256 keeps them all and its key, byte for byte. RC4 and
            // AES-128 make the key from the identifier of the file, which is new, and so /U; /O and /P stay.
            var (was, wasId, wasKey) = Protection(original, user);
            var (now, nowId, nowKey) = Protection(saved, user);
            Assert.Equal(Entry(was, "O"), Entry(now, "O"));
            Equal(was.GetInt("P"), now.GetInt("P"), what + ": /P");
            Equal((was.GetInt("V"), was.GetInt("R")), (now.GetInt("V"), now.GetInt("R")), what + ": version and revision");
            if (was.GetInt("R") >= 5)
            {
                foreach (string entry in new[] { "U", "OE", "UE", "Perms" }) Assert.Equal(Entry(was, entry), Entry(now, entry));
                Assert.Equal(wasKey, nowKey);
                Assert.Equal(wasId, nowId);
            }
            else
            {
                Assert.NotEqual(wasId, nowId);
                Assert.NotEqual(wasKey, nowKey);
                Equal(wasKey.Length, nowKey.Length, what + ": the length of the key");
            }
        }
    }

    [Fact]
    public static async Task EveryWayOfSavingSavesItAndASecondSaveDoesToo()
    {
        byte[] original = Locked();
        var doc = Filled(PdfDocument.Open(original));
        using var stream = new MemoryStream();
        doc.Save(stream);
        AssertFilled(PdfDocument.Open(stream.ToArray(), Owner), "Save(Stream)");
        using var later = new MemoryStream();
        await doc.SaveAsync(later, TestContext.Current.CancellationToken);
        AssertFilled(PdfDocument.Open(later.ToArray()), "SaveAsync(Stream), the second save");
        string path = Path.Combine(Path.GetTempPath(), "nuxpdf-142-" + Guid.NewGuid().ToString("N") + ".pdf");
        try
        {
            doc.Save(path);
            AssertFilled(PdfDocument.Open(path), "Save(path), the third save");
            // A field set between two saves, and one set back to what the file had.
            doc.Form!["name"].SetValue("Grace Hopper");
            doc.Form["agree"].SetChecked(false);
            await doc.SaveAsync(path, TestContext.Current.CancellationToken);
            var again = PdfDocument.Open(TestOutput.Record(File.ReadAllBytes(path), Owner), new PdfOpenOptions { Strict = true });
            Equal("Grace Hopper", again.Form!["name"].Value, "the field that was set after a save");
            False(again.Form["agree"].IsChecked, "the box that was cleared after a save");
            Assert.Empty(again.Warnings);
        }
        finally { File.Delete(path); }

        // What was saved can be filled in and saved again, as the original can: it is a file of the same kind.
        var second = PdfDocument.Open(stream.ToArray());
        second.Form!["name"].SetValue("Again");
        Equal("Again", PdfDocument.Open(TestOutput.Record(second.ToArray(), Owner)).Form!["name"].Value, "a saved file, filled in again");
    }

    [Fact]
    public static void ReadingTheDocumentAndACallThatIsRefusedDoNotStandInTheWay()
    {
        {
            var doc = PdfDocument.Open(Locked());
            // Nothing was set: the copy is the file.
            Equal("as published", PdfDocument.Open(doc.ToArray()).Form!["name"].Value, "a document nothing was done to");
            _ = doc.Catalog.GetDict("AcroForm");
            _ = doc.Trailer.GetDict("Info");
            _ = doc.Outline.Items.Count;
            _ = doc.Info.Title;
            _ = doc.Language;
            _ = doc.Warnings.Count;
            foreach (var page in doc.Pages) _ = (page.Width, page.Height, page.Rotation, page.Dictionary.GetArray("Annots")!.Count);
            foreach (var field in doc.Form!.Fields) _ = (field.Name, field.Type, field.Value, field.States, field.IsReadOnly, field.Dictionary.Get("AP"));
            Assert.Throws<ArgumentException>(() => doc.Form["pick"].SetValue("no such button"));
            Assert.Throws<InvalidOperationException>(() => doc.Form["sign"].SetValue("me"));
            Assert.Throws<InvalidOperationException>(() => doc.Form["name"].SetChecked(true));
            Assert.Throws<ArgumentNullException>(() => doc.Form["name"].SetValue(null!));
            AssertFilled(PdfDocument.Open(TestOutput.Record(Filled(doc).ToArray(), Owner)), "after reading and refused calls");
        }
    }

    [Fact]
    public static void TheOwnerPasswordStillAllowsEverythingAndOtherDocumentsKeepNoList()
    {
        byte[] original = Locked();
        var owner = Filled(PdfDocument.Open(original, Owner));
        owner.Pages[0].Graphics.DrawString("Stamped", new PdfFont(PdfFontFamily.Arimo.Regular, 9), PdfColor.Black, 20, 20);
        owner.Info.Title = "Another title";
        Equal("Another title", PdfDocument.Open(TestOutput.Record(owner.ToArray(), Owner), Owner).Info.Title, "saved with the owner password");
        owner.Security.RemoveEncryption();
        False(PdfDocument.Open(TestOutput.Record(owner.ToArray())).Security.WasEncrypted, "the protection taken off with the owner password");

        // Only a document opened without its owner password notes what sets its fields, and compares when it is saved.
        var noted = typeof(PdfDocument).GetField("_filled", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        Assert.Null(noted.GetValue(owner));
        Assert.Null(noted.GetValue(PdfDocument.Open(owner.ToArray())));
        Assert.Null(noted.GetValue(new PdfDocument()));
        Assert.NotNull(noted.GetValue(PdfDocument.Open(original)));
    }

    // ---- the permissions decide --------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(ProtectionKeptTests.KindNames), MemberType = typeof(ProtectionKeptTests))]
    public static void TheFileHasToPermitFillingInWhichAnnotatingDoesToo(string kind)
    {
        bool two = ProtectionKeptTests.RevisionOf(kind) == 2;
        // Bit 9, FillForms, from revision 3: "even if bit 6 is clear". Revision 2 does not have it: the bit says nothing there.
        var filling = Filled(PdfDocument.Open(Locked(kind, PdfPermissions.FillForms)));
        if (two) True(Refusal(filling, "and this one does not").Contains("it permits None"), "revision 2 with bit 9 alone");
        else AssertFilled(PdfDocument.Open(TestOutput.Record(filling.ToArray(), Owner)), kind + ", FillForms alone");
        // Bit 6, Annotate: "add or modify text annotations, fill in interactive form fields", in every revision.
        AssertFilled(PdfDocument.Open(TestOutput.Record(Filled(PdfDocument.Open(Locked(kind, PdfPermissions.Annotate))).ToArray(), Owner)), kind + ", Annotate alone");
        // Everything but the two: changing the document, assembling it, copying and printing do not allow filling in.
        var others = PdfPermissions.All & ~(PdfPermissions.FillForms | PdfPermissions.Annotate);
        string message = Refusal(Filled(PdfDocument.Open(Locked(kind, others))), "and this one does not", "Open it with the owner password to save a copy");
        False(message.Contains(Allowed), kind + ": a file that does not permit filling in is not told that it does");
        Refusal(PdfDocument.Open(Locked(kind, PdfPermissions.None)), "and this one does not");
    }

    [Fact]
    public static void PermissionsThatAreNotCertainAreRefused()
    {
        // AES-256 holds the permissions twice. /P in the clear, which anyone can edit, says filling in is allowed; under
        // the key of the file it is not. The permissions are those under the key.
        byte[] edited = Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(Locked(Aes256, PdfPermissions.Print)).Replace($"/P {unchecked((int)0xFFFFF0C0) | (int)PdfPermissions.Print}", $"/P {unchecked((int)0xFFFFF0C0) | (int)Fill}"));
        Refusal(Filled(PdfDocument.Open(edited)), "and this one does not");
        // The other way round the file permits it under its key, and /P was changed since: it had to be repaired.
        byte[] narrowed = Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(Locked(Aes256)).Replace($"/P {unchecked((int)0xFFFFF0C0) | (int)Fill}", $"/P {unchecked((int)0xFFFFF0C0) | (int)PdfPermissions.Print}"));
        Refusal(Filled(PdfDocument.Open(narrowed)), Allowed, "had to be repaired", "/Perms");
        // No /Perms at all: nothing shows whether /P is as the file was protected.
        string text = Encoding.Latin1.GetString(Locked(Aes256));
        int at = text.IndexOf("/Perms <", StringComparison.Ordinal);
        byte[] without = Encoding.Latin1.GetBytes(text.Remove(at, text.IndexOf('>', at) + 1 - at));
        Refusal(Filled(PdfDocument.Open(without)), "had to be repaired", "/Perms");
    }

    // ---- everything else is refused, one by one ----------------------------------------------------------------------

    private static readonly PdfFont Arimo = new(PdfFontFamily.Arimo.Regular, 9);

    /// <summary>Each other change, by a method or through the objects of the document, and what the refusal says of it.</summary>
    private static readonly Dictionary<string, (Action<PdfDocument> Change, string Says)> Others = new()   // Says: parts of the message, with | between them
    {
        ["drawing on a page"] = (doc => doc.Pages[0].Graphics.DrawString("Stamped", Arimo, PdfColor.Black, 20, 20), "page 1"),
        ["drawing under a page"] = (doc => { using var g = doc.Pages[0].CreateGraphics(PdfContentLayer.Under); g.DrawRectangle(null, PdfColor.Black, 0, 0, 9, 9); }, "page 1"),
        ["flattening the form"] = (doc => doc.Form!.Flatten(), "the document catalog"),
        ["adding a page"] = (doc => doc.AddPage(), "the list of the pages"),
        ["removing a page"] = (doc => { doc.AddPage(); doc.RemovePage(0); }, "something other than the values"),
        ["moving a page"] = (doc => { doc.AddPage(); doc.MovePage(1, 0); }, "something other than the values"),
        ["importing pages"] = (doc => doc.ImportPages(PdfDocument.Open(Asset("form.pdf"))), "something other than the values"),
        ["a bookmark"] = (doc => doc.Outline.Add("Start", doc.Pages[0]), "the document catalog (object|/Outlines"),
        ["a link"] = (doc => doc.Pages[0].AddLink(new PdfRect(0, 0, 9, 9), "https://example.com/"), "something other than the values"),
        ["the title"] = (doc => doc.Info.Title = "Another", "the document information (object|/Title"),
        ["the modification date"] = (doc => doc.Info.ModificationDate = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero), "/ModDate"),
        ["the language"] = (doc => doc.Language = "de", "the document catalog (object|/Lang"),
        ["the print scaling"] = (doc => doc.PrintScaling = false, "the document catalog (object|/ViewerPreferences"),
        ["the rotation of a page"] = (doc => doc.Pages[0].Rotation = 90, "page 1 (object|/Rotate"),
        ["another protection"] = (doc => doc.Security.Encrypt("", "mine"), "Security.Encrypt was called"),
        ["no protection"] = (doc => doc.Security.RemoveEncryption(), "Security.RemoveEncryption was called"),
        ["the same bytes on every save"] = (doc => doc.Reproducible = true, "its protection cannot be taken off"),
        ["a read-only field"] = (doc => doc.Form!["fixed"].SetValue("mine"), "the field 'fixed' was set, and the file marks it as read-only"),
        ["a read-only field that is said not to be one"] = (doc => { doc.Form!["fixed"].Dictionary.Remove("Ff"); doc.Form["fixed"].SetValue("mine"); }, "the field 'fixed' was set, and the file marks it as read-only"),
        // Through the objects, which are public: nothing has to tell the document that they were changed.
        ["an entry of the catalog"] = (doc => doc.Catalog.Set("PageLayout", "TwoColumnLeft"), "the document catalog (object|/PageLayout"),
        ["a value in the trailer"] = (doc => doc.Trailer["Kept"] = new PdfNumber(1), "The trailer of the document differs"),
        ["an attachment"] = (doc => doc.Catalog["Names"] = new PdfDictionary { ["EmbeddedFiles"] = new PdfDictionary { ["Names"] = new PdfArray() } }, "the document catalog (object|/Names"),
        ["an entry of the trailer"] = (doc => doc.Trailer["Info"] = new PdfRef(new PdfDictionary()), "something other than the values"),
        ["the document information itself"] = (doc => doc.Trailer.GetDict("Info")!.SetText("Author", "Me"), "the document information (object|/Author"),
        ["a value set in the dictionary"] = (doc => doc.Form!["fixed"].Dictionary.SetText("V", "mine"), "the form field or widget 'fixed' (object|/V differs"),
        ["a default value"] = (doc => doc.Form!["name"].Dictionary.SetText("DV", "mine"), "'name' (object"),
        ["the rectangle of a field"] = (doc => doc.Form!["name"].Dictionary["Rect"] = new PdfArray(new PdfObject[] { new PdfNumber(0L), new PdfNumber(0L), new PdfNumber(300L), new PdfNumber(200L) }), "/Rect differs"),
        ["the drawing of a box"] = (doc => ((PdfStream)doc.Form!["agree"].Dictionary.GetDict("AP")!.GetDict("N")!.Get("Yes")!).RawData = "0 0 300 200 re f"u8.ToArray(), "its data differs"),
        ["a drawing of its own for a field"] = (doc => doc.Form!["fixed"].Dictionary["AP"] = new PdfDictionary { ["N"] = new PdfRef(PdfStream.Create("0 0 300 200 re f"u8.ToArray(), compress: false, new PdfDictionary())) }, "'fixed' (object|/AP differs"),
        ["a field made read-only"] = (doc => doc.Form!["name"].Dictionary.Set("Ff", 1L), "/Ff differs"),
        ["a field more in the form"] = (doc => doc.Catalog.GetDict("AcroForm")!.GetArray("Fields")!.Add(new PdfRef(new PdfDictionary { ["FT"] = new PdfName("Tx"), ["T"] = PdfString.FromText("more") })), "/AcroForm differs"),
        ["a note on the page"] = (doc => doc.Pages[0].Dictionary.GetArray("Annots")!.Add(new PdfRef(new PdfDictionary { ["Subtype"] = new PdfName("Text") })), "page 1 (object|/Annots"),
        ["the content of a page"] = (doc => ((PdfStream)doc.Pages[0].Dictionary.Get("Contents")!).RawData = "0 0 300 200 re f"u8.ToArray(), "the content of page 1"),
        ["what a reference leads to"] = (doc => ((PdfRef)doc.Pages[0].Dictionary["Contents"]!).Value = PdfStream.Create("0 0 300 200 re f"u8.ToArray(), compress: false, new PdfDictionary()), "the content of page 1"),
        ["the font of the page"] = (doc => doc.Pages[0].Dictionary.GetDict("Resources")!.GetDict("Font")!.GetDict("F1")!.Set("BaseFont", "Courier"), "/BaseFont differs"),
        ["the metadata"] = (doc => doc.Catalog.Remove("Metadata"), "the document catalog (object|/Metadata"),
        ["a button more before the group is set"] = (doc => { ((PdfDictionary)doc.Form!["pick"].Dictionary.GetArray("Kids")![0]!).GetDict("AP")!.GetDict("N")!["C"] = new PdfRef(PdfStream.Create("0 0 300 200 re f"u8.ToArray(), compress: false, new PdfDictionary())); doc.Form["pick"].SetValue("C"); }, "setting its fields again on the file as it was opened failed"),
    };

    public static TheoryData<string> OtherChanges => [.. Others.Keys];

    [Theory]
    [MemberData(nameof(OtherChanges))]
    public static void AnyOtherChangeIsRefusedHoweverItWasMade(string change)
    {
        // The same bytes on every save cannot be had of any protected document: that is not about the password.
        var type = change == "the same bytes on every save" ? typeof(InvalidOperationException) : typeof(PdfPasswordException);
        foreach (string kind in new[] { Aes256, Rc4 })
        {
            // Alone, before the fields are set, and after.
            foreach (int when in new[] { 0, 1, 2 })
            {
                var doc = PdfDocument.Open(Locked(kind));
                if (when == 2) Filled(doc);
                Others[change].Change(doc);
                if (when == 1 && doc.Form is { Fields.Count: > 0 }) Filled(doc);
                Refusal(type, doc, Others[change].Says.Split('|'));
                // Once refused, always: nothing that a save does makes the change go away.
                Refusal(type, doc, Others[change].Says.Split('|'));
            }
        }
        // The same with the owner password is saved, where the call itself allows it: it is the password that decides.
        if (change is "a read-only field that is said not to be one" or "a button more before the group is set" or "another protection" or "no protection" or "the same bytes on every save") return;
        var owner = PdfDocument.Open(Locked(), Owner);
        Others[change].Change(owner);
        TestOutput.Record(owner.ToArray(), Owner);
    }

    [Fact]
    public static void ARefusalDoesNotUndoWhatWasSavedBeforeAndPagesAreNotCopiedOut()
    {
        byte[] original = Locked();
        var doc = Filled(PdfDocument.Open(original));
        byte[] good = doc.ToArray();
        doc.Info.Title = "Another";
        Refusal(doc, "the document information");
        AssertFilled(PdfDocument.Open(good), "the save before the change");
        // The bytes of an array that a document was opened from are read again when it is saved. Another file in
        // them, protected by somebody else or by nobody, is not saved under the protection of the first.
        foreach (byte[] other in new[] { Locked(user: "", allowed: Fill | PdfPermissions.Annotate), PdfDocument.Open(original, Owner).ToArray() })
        {
            byte[] bytes = [.. original, .. new byte[4096]];
            var swapped = Filled(PdfDocument.Open(bytes));
            Array.Clear(bytes);
            other.CopyTo(bytes, 0);
            Refusal(swapped, "It was not saved, because");
        }
        // As before: the pages of such a document are not copied into another, filled in or not.
        string message = Assert.Throws<PdfPasswordException>(() => new PdfDocument().ImportPages(Filled(PdfDocument.Open(original)))).Message;
        True(message.Contains("copy its pages"), message);
        Assert.Throws<PdfPasswordException>(() => PdfDocument.Merge(PdfDocument.Open(original), PdfDocument.Open(original)));
    }

    /// <summary>
    /// The document is read whole by a first save, so only the second reading sees the other file: one whose password is
    /// another, or one that nobody protected. Either is told as bytes that were changed, and not as a wrong password.
    /// </summary>
    [Theory]
    [InlineData("another password")]
    [InlineData("no protection")]
    public static void BytesThatBecameAnotherFileSinceAreToldAsThat(string other)
    {
        byte[] file = Locked(), into;
        if (other == "no protection")
        {
            var free = PdfDocument.Open(file, Owner);
            free.Security.RemoveEncryption();
            into = free.ToArray();
        }
        else into = Locked(user: "their own");
        byte[] bytes = [.. file, .. new byte[into.Length]];
        var doc = Filled(PdfDocument.Open(bytes));
        AssertFilled(PdfDocument.Open(doc.ToArray()), "the save before the change");
        Array.Clear(bytes);
        into.CopyTo(bytes, 0);
        Refusal(doc, Allowed, "the bytes the document was opened from were changed since, and are no longer the same protected file");
    }

    /// <summary>
    /// A state that SetValue took only because the program had put it into one of two boxes of a name. On the file as
    /// it was opened SetValue refuses it, as something it does not support, and that is told as another change.
    /// </summary>
    [Fact]
    public static void AStateThatOnlyAChangedBoxHasIsAnotherChange()
    {
        var doc = PdfDocument.Open(Locked(form: new Form(Objects: [text => $"<</FT /Btn /T {text("agree")} /V /Off /AS /Off /Type /Annot /Subtype /Widget /Rect [140 125 156 141] /P 3 0 R /F 4 /AP <</N <</On 14 0 R /Off 15 0 R>>>>>>"])));
        Assert.Throws<PdfNotSupportedException>(() => doc.Form!["agree"].SetValue("Yes"));
        var second = (PdfDictionary)doc.Catalog.GetDict("AcroForm")!.GetArray("Fields")!.Items[6].Resolve();
        var states = second.GetDict("AP")!.GetDict("N")!;
        states["Yes"] = states.Get("On")!;
        doc.Form!["agree"].SetValue("Yes");
        Refusal(doc, Allowed, "setting its fields again on the file as it was opened failed", "cannot be set to the state 'Yes'");
    }

    // ---- signatures, repairs, XFA, metadata in the clear -------------------------------------------------------------

    [Fact]
    public static void ASignedOrCertifiedFileIsRefusedAndUsageRightsStayAsTheyAre()
    {
        const string Signature = "<</Type /Sig /Filter /Adobe.PPKLite /SubFilter /adbe.pkcs7.detached /ByteRange [0 10 20 30] /Contents <3082010A>>>";
        Refusal(Filled(PdfDocument.Open(Locked(form: new Form(Sign: " /V 18 0 R", Objects: [_ => Signature])))), Allowed, "the file is signed");
        Refusal(PdfDocument.Open(Locked(form: new Form(Sign: " /V 18 0 R", Objects: [_ => Signature]))), "the file is signed");
        Refusal(Filled(PdfDocument.Open(Locked(certified: true))), "the file is certified (/Perms /DocMDP)");
        // A signature field on a page that the form does not list.
        string listed = Encoding.Latin1.GetString(Locked(form: new Form(Sign: " /V 18 0 R", Objects: [_ => Signature])));
        const string InTheForm = "/Fields [8 0 R 9 0 R 10 0 R 13 0 R 16 0 R 17 0 R ]";
        True(listed.Contains(InTheForm) && listed.Contains("/Annots [8 0 R 9 0 R 11 0 R 12 0 R 13 0 R 16 0 R 17 0 R ]"), "the test file lists the signature field in the form and on the page");
        var onThePageOnly = PdfDocument.Open(Encoding.Latin1.GetBytes(listed.Replace(InTheForm, "/Fields [8 0 R 9 0 R 10 0 R 13 0 R 16 0 R" + new string(' ', 8) + "]")));
        Assert.Null(onThePageOnly.Form!.FindField("sign"));
        Refusal(Filled(onThePageOnly), "the file is signed");
    }

    [Theory]
    [InlineData(Aes256)]
    [InlineData("AES-128")]
    public static void UsageRightsAreTakenOutOfTheCopyAndNothingElseGoesWithThem(string kind)
    {
        // Usage rights are no signature of a person: a signature of the publisher over the bytes of the file, which
        // no copy has. A save takes them out of every file (NUXPDF-150), and so out of this document and out of the
        // second reading it is compared with.
        const string Signature = "<</Type /Sig /Filter /Adobe.PPKLite /SubFilter /adbe.pkcs7.detached /ByteRange [0 10 20 30] /Contents <3082010A> /Reference [<</Type /SigRef /TransformMethod /UR3>>]>>";
        byte[] rights = Locked(kind, form: new Form(Catalog: " /Perms <</UR3 18 0 R>>", WholeXmp: true, Objects: [_ => Signature]));
        var doc = Filled(PdfDocument.Open(rights));
        byte[] saved = TestOutput.Record(doc.ToArray(), Owner);
        Equal(PdfWarningKind.UsageRightsRemoved, Assert.Single(doc.Warnings).Kind, kind + ": the warning");
        var back = PdfDocument.Open(saved, new PdfOpenOptions { Strict = true });
        AssertFilled(back, kind + ", a file with usage rights");
        False(back.Catalog.ContainsKey("Perms"), kind + ": /Perms in the copy");
        False(back.Security.HasOwnerAccess, kind + ": owner access to the copy");
        // A second save, and a document that was only read.
        doc.Form!["name"].SetValue("Grace Hopper");
        Equal("Grace Hopper", PdfDocument.Open(doc.ToArray()).Form!["name"].Value, kind + ": the value of a second save");
        Assert.Single(doc.Warnings);
        False(PdfDocument.Open(PdfDocument.Open(rights).ToArray()).Catalog.ContainsKey("Perms"), kind + ": /Perms in a copy of a document that was only read");

        // Nothing rides along: whatever else is done to /Perms is a change like any other.
        var more = Filled(PdfDocument.Open(rights));
        more.Catalog.GetDict("Perms")!["Mine"] = PdfBool.True;
        Refusal(more, "the document catalog", "/Perms differs");
        // A save that was refused saved nothing, and says nothing of usage rights that it took out on the way.
        Assert.DoesNotContain(more.Warnings, warning => warning.Kind == PdfWarningKind.UsageRightsRemoved);
        // The change taken back, the document is saved: /Perms, which the refused save left with nothing in it,
        // goes as it does in the second reading.
        more.Catalog.GetDict("Perms")!.Remove("Mine");
        var afterRefusal = PdfDocument.Open(TestOutput.Record(more.ToArray(), Owner), new PdfOpenOptions { Strict = true });
        AssertFilled(afterRefusal, kind + ", saved after a refusal");
        False(afterRefusal.Catalog.ContainsKey("Perms"), kind + ": /Perms in a copy that was saved after a refusal");
        Equal(PdfWarningKind.UsageRightsRemoved, Assert.Single(more.Warnings).Kind, kind + ": the warning of the save after a refusal");
        // An empty /Perms that the file has itself is not taken out: it is the file's, and no usage rights went.
        var empty = Filled(PdfDocument.Open(Locked(kind, form: new Form(Catalog: " /Perms <<>>", WholeXmp: true))));
        True(PdfDocument.Open(empty.ToArray()).Catalog.ContainsKey("Perms"), kind + ": an empty /Perms of a file without usage rights");
        Assert.Empty(empty.Warnings);
        var other = Filled(PdfDocument.Open(rights));
        other.Catalog["Perms"] = new PdfDictionary { ["UR3"] = new PdfDictionary(), ["DocMDP"] = new PdfDictionary() };
        Refusal(other, "the document catalog", "/Perms differs");
        // Taken out by hand it is what the save does anyway, and no change.
        var byHand = Filled(PdfDocument.Open(rights));
        byHand.Catalog.Remove("Perms");
        AssertFilled(PdfDocument.Open(byHand.ToArray()), kind + ", usage rights taken out by hand");
        // A certification beside the usage rights is refused as it is without them.
        byte[] certified = Locked(kind, form: new Form(Catalog: " /Perms <</UR3 18 0 R /DocMDP 18 0 R>>", Objects: [_ => Signature]));
        var refused = Filled(PdfDocument.Open(certified));
        Refusal(refused, "the file is certified (/Perms /DocMDP)");
        True(refused.Catalog.GetDict("Perms")!.ContainsKey("DocMDP"), "the certification of a document whose save was refused");
    }

    [Fact]
    public static void AFileThatHadToBeRepairedIsRefusedAndAnIrregularFormIsNot()
    {
        // The table of the file is of no use: every object is found by reading through the file.
        byte[] original = Locked(Rc4);
        string text = Encoding.Latin1.GetString(original);
        byte[] damaged = Encoding.Latin1.GetBytes(text.Replace("startxref\n", "startxref\n1"));
        var doc = Filled(PdfDocument.Open(damaged));
        Assert.NotEmpty(doc.Warnings);
        Refusal(doc, Allowed, "the file had to be repaired to be read", "The first repair: " + doc.Warnings[0].Message);
        // The same file opened with the owner password is saved, repaired.
        TestOutput.Record(Filled(PdfDocument.Open(damaged, Owner)).ToArray(), Owner);

        // A repair that is found only when the object is read, which for an object nothing asked for is the save.
        byte[] late = Encoding.Latin1.GetBytes(text.Replace("/Subtype /Type1 /BaseFont /Helvetica>>", "/Subtype /Type1 /BaseFont /Helvetica)>"));
        var unread = Filled(PdfDocument.Open(late));
        Refusal(unread, "the file had to be repaired to be read");

        // Two fields of one name are one field to a viewer, and are read as one: a warning, and nothing of the file is
        // read differently for it.
        var twice = PdfDocument.Open(Locked(form: new Form(Objects: [text => $"<</FT /Tx /T {text("name")} /V {text("as published")} /Type /Annot /Subtype /Widget /Rect [140 150 240 166] /P 3 0 R /F 4>>"])));
        Filled(twice);
        Assert.Contains(twice.Warnings, warning => warning.Message.Contains("fields of the name 'name'"));
        var back = PdfDocument.Open(TestOutput.Record(twice.ToArray(), Owner));
        AssertFilled(back, "a form with two fields of one name");
    }

    [Theory]
    [InlineData(Aes256)]
    [InlineData("AES-128")]
    public static void AnXfaFormBesideTheFieldsIsTakenOutWithItsWarning(string kind)
    {
        var form = new Form(Acro: " /XFA 18 0 R", Catalog: " /NeedsRendering true", Objects: [_ => RawPdf.Stream("", [])]);
        var doc = PdfDocument.Open(Locked(kind, form: form));
        // Kept while the form is only read.
        True(PdfDocument.Open(doc.ToArray()).Catalog.GetDict("AcroForm")!.ContainsKey("XFA"), "the XFA form of a document that was only read");
        Filled(doc);
        Assert.Contains(doc.Warnings, warning => warning.Kind == PdfWarningKind.XfaFormRemoved);
        var back = PdfDocument.Open(TestOutput.Record(doc.ToArray(), Owner));
        AssertFilled(back, kind + ", with an XFA form");
        False(back.Catalog.GetDict("AcroForm")!.ContainsKey("XFA") || back.Catalog.ContainsKey("NeedsRendering"), "the XFA form in the copy");
        // Taken out by hand, and not by setting a field, it is a change like any other.
        var byHand = PdfDocument.Open(Locked(kind, form: form));
        byHand.Catalog.GetDict("AcroForm")!.Remove("XFA");
        Refusal(byHand, "/AcroForm differs");
    }

    [Theory]
    [InlineData(Aes256)]
    [InlineData("AES-256, revision 5")]
    [InlineData("AES-128")]
    public static void MetadataThatTheFileLeavesReadableStaysReadable(string kind)
    {
        byte[] saved = TestOutput.Record(Filled(PdfDocument.Open(Locked(kind, encryptMetadata: false))).ToArray(), Owner);
        True(Encoding.Latin1.GetString(saved).Contains("Words of the metadata"), kind + ": the metadata in the clear");
        False(Encoding.Latin1.GetString(saved).Contains("Ada Lovelace"), kind + ": a value in the clear");
        AssertFilled(PdfDocument.Open(saved, new PdfOpenOptions { Strict = true }), kind + ", metadata in the clear");
    }

    // ---- more than one save, the clock, and what is found only late --------------------------------------------------

    [Theory]
    [InlineData(Aes256, false)]
    [InlineData(Aes256, true)]
    [InlineData("AES-128", false)]
    [InlineData(Rc4, true)]
    public static void ADocumentIsSavedAgainAndAfterARefusalWithMetadataThatEverySaveWritesAnew(string kind, bool strict)
    {
        // The metadata of this file is brought up to date by every save, as that of a real form is, and its stream
        // has /Length as the last entry, not the first: what a save leaves in the document has to be the same in
        // the second reading.
        byte[] original = Locked(kind, form: new Form(WholeXmp: true));
        PdfDocument Opened() => PdfDocument.Open(original, new PdfOpenOptions { Strict = strict });
        var doc = Filled(Opened());
        byte[] first = TestOutput.Record(doc.ToArray(), Owner);
        Assert.Empty(doc.Warnings);
        AssertFilled(PdfDocument.Open(first, new PdfOpenOptions { Strict = true }), kind + ", the first save");
        doc.Form!["name"].SetValue("Grace Hopper");
        byte[] second = TestOutput.Record(doc.ToArray(), Owner);
        Equal("Grace Hopper", PdfDocument.Open(second, new PdfOpenOptions { Strict = true }).Form!["name"].Value, kind + ": the value of the second save");
        byte[] third = TestOutput.Record(doc.ToArray(), Owner);
        Equal("Grace Hopper", PdfDocument.Open(third).Form!["name"].Value, kind + ": the value of a third save with nothing set between");

        // Refused, the change taken back, and saved: a refused save leaves nothing behind that stands in the way.
        var refused = Filled(Opened());
        refused.Language = "en";
        Refusal(refused, "the document catalog");
        refused.Catalog.Remove("Lang");
        refused.Form!["name"].SetValue("Ada Lovelace");
        AssertFilled(PdfDocument.Open(TestOutput.Record(refused.ToArray(), Owner)), kind + ", after a refusal and the change taken back");
        refused.Form["agree"].SetChecked(false);
        False(PdfDocument.Open(refused.ToArray()).Form!["agree"].IsChecked, kind + ": a box emptied after that");

        // The same entries in another order are another file, and the message does not call it other data.
        var turned = Filled(Opened());
        var drawing = Assert.IsType<PdfStream>(turned.Form!["agree"].Dictionary.GetDict("AP")!.GetDict("N")!.Get("Yes")!.Resolve());
        var entries = drawing.Dictionary.Entries.ToList();
        True(entries.Count > 2, "the drawing of the box has more than one entry");
        drawing.Dictionary.Entries.Clear();
        foreach (var (key, value) in entries.AsEnumerable().Reverse()) drawing.Dictionary[key] = value;
        string message = Refusal(turned, "the order of its entries differs");
        False(message.Contains("data differs"), message);
    }

    [Fact]
    public static void BothReadingsAreSavedAtOneTimeWhichTheClockGivesOnce()
    {
        var doc = Filled(PdfDocument.Open(Locked(form: new Form(WholeXmp: true))));
        // A clock that never gives the same time twice, and no time near the computer's.
        int asked = 0;
        var start = new DateTimeOffset(2001, 2, 3, 4, 5, 6, TimeSpan.Zero);
        doc.Clock = () => start.AddDays(asked++);
        byte[] first = doc.ToArray();
        Equal(1, asked, "how often the first save asked for the time");
        Equal(start, PdfDocument.Open(first).Info.ModificationDate, "the time of the first save");
        doc.Form!["name"].SetValue("Grace Hopper");
        byte[] second = doc.ToArray();
        Equal(2, asked, "how often two saves asked for the time");
        Equal(start.AddDays(1), PdfDocument.Open(second).Info.ModificationDate, "the time of the second save");
        Equal("Grace Hopper", PdfDocument.Open(second).Form!["name"].Value, "the value of the second save");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void AReadOnlyFieldThatSharesItsNameWithOneThatIsNotIsNotSet(bool readOnlyFirst)
    {
        // Two entries of one name are one field, and setting it sets both.
        string other = readOnlyFirst ? "" : " /Ff 1";
        var form = new Form(Name: readOnlyFirst ? " /Ff 1" : "", Objects: [text => $"<</FT /Tx{other} /T {text("name")} /V {text("as published")} /Type /Annot /Subtype /Widget /Rect [140 150 240 166] /P 3 0 R /F 4>>"]);
        var doc = Filled(PdfDocument.Open(Locked(form: form)));
        Refusal(doc, "the field 'name' was set, and the file marks it as read-only");
        // Left alone, the rest of the form is saved.
        var rest = PdfDocument.Open(Locked(form: form));
        rest.Form!["agree"].SetChecked(true);
        True(PdfDocument.Open(TestOutput.Record(rest.ToArray(), Owner)).Form!["agree"].IsChecked, "the box of a form whose read-only field was left alone");
    }

    [Fact]
    public static void ARepairThatIsToldOnlyWhileTheFileIsEncryptedIsRefusedToo()
    {
        // RC4 of revision 3 has no way to leave metadata readable. This file says so all the same and has it in the
        // clear: it is read as it is, and the copy would have it encrypted, which is told when the copy is encrypted.
        byte[] original = Locked(Rc4, encryptMetadata: false);
        True(Encoding.Latin1.GetString(original).Contains("Words of the metadata"), "the test file has its metadata in the clear");
        var doc = Filled(PdfDocument.Open(original));
        Assert.DoesNotContain(doc.Warnings, warning => warning.Kind == PdfWarningKind.ObjectRepaired);
        Refusal(doc, Allowed, "the file had to be repaired to be read or to be saved", "The first repair: ");
        Assert.Contains(doc.Warnings, warning => warning.Message.Contains("without decrypting it"));
        string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            Assert.Throws<PdfPasswordException>(() => doc.Save(path));
            False(File.Exists(path), "a file was made by a refused save");
        }
        finally { File.Delete(path); }
        // With the owner password it is saved, with its warning.
        TestOutput.Record(Filled(PdfDocument.Open(original, Owner)).ToArray(), Owner);
    }

    /// <summary>Memory that shows other bytes every time it is asked for.</summary>
    private sealed class ChangingMemory : System.Buffers.MemoryManager<byte>
    {
        private int _asked;
        public override Span<byte> GetSpan() => Encoding.ASCII.GetBytes(_asked++ % 2 == 0 ? "0 0 9 9 re f" : "9 9 0 0 re S");
        public override System.Buffers.MemoryHandle Pin(int elementIndex = 0) => throw new NotSupportedException();
        public override void Unpin() { }
        protected override void Dispose(bool disposing) { }
    }

    [Fact]
    public static void TheDataOfAStreamIsWhatItWasWhenItWasSet()
    {
        // What a save checks and what it writes are two readings of the data. Memory that is no array is copied when
        // it is set, so that both read the same.
        var stream = new PdfStream(new PdfDictionary(), new ChangingMemory().Memory[..12]);
        var changing = new ChangingMemory().Memory[..12];
        False(changing.Span.SequenceEqual(changing.Span), "the memory of the test shows the same bytes twice");
        Equal(Encoding.ASCII.GetString(stream.RawData.Span), Encoding.ASCII.GetString(stream.RawData.Span), "the data that the stream was made with, read twice");
        stream.RawData = new ChangingMemory().Memory[..12];
        Equal(Encoding.ASCII.GetString(stream.RawData.Span), Encoding.ASCII.GetString(stream.RawData.Span), "data that was set later, read twice");
        // An array is kept as it is, not copied.
        byte[] array = [1, 2, 3];
        stream.RawData = array;
        True(System.Runtime.InteropServices.MemoryMarshal.TryGetArray(stream.RawData, out var kept) && ReferenceEquals(kept.Array, array), "an array is kept");
        // And in a document: such a stream as the content of a page is another change, and is refused whatever it shows.
        var doc = Filled(PdfDocument.Open(Locked()));
        Assert.IsType<PdfStream>(doc.Pages[0].Dictionary.Get("Contents")!.Resolve()).RawData = new ChangingMemory().Memory[..12];
        Refusal(doc, "the content of page 1");
    }

    [Fact]
    public static void WhatSettingAFieldOverwritesIsNoChange()
    {
        // Only what would be written counts. A value put into the dictionary, a drawing of the program's own and a state
        // changed by hand are gone once the field is set: the document is then the file with its fields set.
        var doc = PdfDocument.Open(Locked());
        doc.Form!["name"].Dictionary.SetText("V", "mine");
        doc.Form["name"].Dictionary["AP"] = new PdfDictionary { ["N"] = new PdfRef(PdfStream.Create("0 0 300 200 re f"u8.ToArray(), compress: false, new PdfDictionary())) };
        doc.Form["agree"].Dictionary.Set("AS", "Yes");
        Refusal(doc, "'name' (object");
        AssertFilled(PdfDocument.Open(TestOutput.Record(Filled(doc).ToArray(), Owner)), "set after the dictionaries were changed");
        // And the other way round it is a change.
        doc.Form["agree"].Dictionary.Set("V", "Off");
        Refusal(doc, "'agree' (object", "/V differs");
        // Pages added and taken away again leave the document as it was.
        var pages = Filled(PdfDocument.Open(Locked()));
        pages.AddPage();
        pages.RemovePage(1);
        AssertFilled(PdfDocument.Open(TestOutput.Record(pages.ToArray(), Owner)), "a page added and removed");
    }

    private static void False(bool condition, string what) => True(!condition, what);
}
