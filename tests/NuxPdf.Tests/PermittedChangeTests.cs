using System.Diagnostics;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-315. A protected file that anyone can open, without a password, goes by its own permissions: what they allow is
/// saved under the protection of the file, and the rest is refused, with the name of the permission that is missing.
/// </summary>
public static class PermittedChangeTests
{
    private const PdfPermissions Copy = PdfPermissions.CopyContent, Modify = PdfPermissions.Modify, Assemble = PdfPermissions.Assemble,
        Annotate = PdfPermissions.Annotate, Fill = PdfPermissions.FillForms, Print = PdfPermissions.Print;
    private static readonly string[] Kinds = ["RC4 40", "RC4 128", "AES-128", "AES-256, revision 5", "AES-256, revision 6"];

    /// <summary>Two pages, a field, a comment, a link and a bookmark: "" opens it, or the user password.</summary>
    private static byte[] Locked(PdfPermissions allowed, string user = "")
    {
        var doc = new PdfDocument();
        var font = new PdfFont(PdfFontFamily.Arimo.Regular, 12);
        for (int i = 1; i <= 3; i++) doc.AddPage(new PageSize(300, 200)).Graphics.DrawString($"Page {i}", font, PdfColor.Black, 20, 40);
        doc.Pages[0].AddField(new PdfRect(20, 60, 100, 16), new NuxPdf.Layout.TextField("name"));
        doc.Pages[0].AddComment(new PdfRect(200, 20, 20, 20), new PdfComment(PdfCommentKind.Note, "First"));
        doc.Pages[0].AddLink(new PdfRect(20, 100, 50, 10), doc.Pages[2]);
        doc.Outline.Add("Start", doc.Pages[0]);
        doc.Security.Encrypt(user, "owner", allowed);
        return doc.ToArray();
    }

    private static readonly Dictionary<string, (Action<PdfDocument> Change, PdfPermissions Takes)> Changes = new()
    {
        ["a stamp"] = (doc => doc.Pages[0].Graphics.DrawString("PAID", new PdfFont(PdfFontFamily.Arimo.Regular, 30), PdfColor.Black, 50, 90), Modify),
        ["the title"] = (doc => doc.Info.Title = "Another", Modify),
        ["a link"] = (doc => doc.Pages[1].AddLink(new PdfRect(0, 0, 9, 9), "https://example.com/"), Modify | Annotate),
        ["the content through the objects"] = (doc => doc.Pages[1].Dictionary.GetArray("Contents")!.Items[0] = new PdfRef(PdfStream.Create("0 0 9 9 re f"u8.ToArray())), Modify),
        ["an attachment"] = (doc => doc.AttachFile("a.txt", "Hello"u8.ToArray()), Modify),
        ["the size of a page"] = (doc => doc.Pages[1].Dictionary["CropBox"] = new PdfArray(0, 0, 100, 100), Modify),
        ["a page more"] = (doc => doc.AddPage().Graphics.DrawString("New", new PdfFont(PdfFontFamily.Arimo.Regular, 12), PdfColor.Black, 9, 20), Assemble),
        ["a page taken out"] = (doc => doc.RemovePage(1), Assemble),
        ["a page that a link leads to taken out"] = (doc => doc.RemovePage(2), Assemble),
        ["a page moved"] = (doc => doc.MovePage(2, 0), Assemble),
        ["a page turned"] = (doc => doc.Pages[1].Rotation = 90, Assemble),
        ["pages of another file"] = (doc => { var other = new PdfDocument(); other.AddPage(); doc.ImportPages(other); }, Assemble),
        ["a bookmark"] = (doc => doc.Outline.Add("More", doc.Pages[1]), Assemble),
        ["a page taken out and a stamp"] = (doc => { doc.RemovePage(1); doc.Pages[0].Graphics.DrawLine(PdfPen.Black(), 0, 0, 9, 9); }, Assemble | Modify),
        ["a comment"] = (doc => doc.Pages[1].AddComment(new PdfRect(20, 20, 20, 20), new PdfComment(PdfCommentKind.Note, "More")), Annotate),
        ["a comment taken out"] = (doc => doc.Pages[0].Comments[0].Remove(), Annotate),
        ["a comment that runs a script"] = (doc => ((PdfDictionary)doc.Pages[0].Dictionary.GetArray("Annots")!.First(a => (a.Resolve() as PdfDictionary)?.GetName("Subtype") == "Text").Resolve())["A"] = new PdfDictionary { ["S"] = new PdfName("JavaScript") }, Modify | Annotate),
        ["a comment and a field"] = (doc => { doc.Pages[1].AddComment(new PdfRect(20, 20, 20, 20), new PdfComment(PdfCommentKind.Note, "More")); doc.Form["name"].SetValue("Ada"); }, Annotate),
        ["a field through the objects"] = (doc => doc.Form["name"].Dictionary.SetText("V", "mine"), Modify | Annotate),
        ["a field more"] = (doc => doc.Pages[1].AddField(new PdfRect(20, 60, 100, 16), new NuxPdf.Layout.TextField("more")), Modify | Annotate),
        ["the form flattened"] = (doc => doc.Form.Flatten(), Modify | Annotate),
    };

    public static TheoryData<string> Names => [.. Changes.Keys];

    /// <summary>Each change is saved with just the permissions it takes, and refused where one of them is missing, by its name.</summary>
    [Theory]
    [MemberData(nameof(Names))]
    public static void AChangeTakesItsPermission(string name)
    {
        var (change, takes) = Changes[name];
        foreach (var also in new[] { PdfPermissions.None, Fill | Copy })
        {
            var doc = PdfDocument.Open(Locked(takes | also));
            change(doc);
            // Twice: what one save leaves in the document is no change of the program's.
            foreach (byte[] saved in new[] { doc.ToArray(), doc.ToArray() })
            {
                TestOutput.Record(saved, "owner");
                var again = PdfDocument.Open(saved);
                Equal((takes | also, false, PdfEncryptionAlgorithm.Aes256), (again.Security.Permissions, again.Security.HasOwnerAccess, again.Security.Algorithm), name);
                True(PdfDocument.Open(saved, "owner").Security.HasOwnerAccess, name + ": the owner password");
                EveryStreamIsRead(saved, name);
            }
        }
        foreach (var missing in new[] { Modify, Assemble, Annotate }.Where(one => takes.HasFlag(one)))
        {
            var allowed = PdfPermissions.All & ~missing;
            var doc = PdfDocument.Open(Locked(allowed));
            change(doc);
            for (int i = 0; i < 2; i++)
            {
                string message = Assert.Throws<PdfPasswordException>(() => doc.ToArray()).Message;
                Assert.Contains($"takes a permission that the file does not give: {missing}. It permits {allowed}.", message);
            }
        }
        // With every permission that allows a change nothing is compared.
        var all = PdfDocument.Open(Locked(PdfPermissions.All));
        change(all);
        Equal(PdfPermissions.All, PdfDocument.Open(all.ToArray()).Security.Permissions);
        // Opened with the owner password, the same.
        var owned = PdfDocument.Open(Locked(PdfPermissions.None), "owner");
        change(owned);
        foreach (byte[] saved in new[] { all.ToArray(), owned.ToArray(), owned.ToArray() }) EveryStreamIsRead(TestOutput.Record(saved, "owner"), name);
        // A user password is another matter: such a file goes by its owner password, as before.
        var user = PdfDocument.Open(Locked(PdfPermissions.All, "user"), "user");
        change(user);
        Assert.Throws<PdfPasswordException>(() => user.ToArray());
    }

    /// <summary>A file opens also when a stream in it was encrypted twice or not at all, or is not packed as it says. So every one is unpacked.</summary>
    private static void EveryStreamIsRead(byte[] file, string name)
    {
        var doc = PdfDocument.Open(file, "owner");
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var left = new Stack<PdfObject>([doc.Catalog]);
        int streams = 0;
        while (left.TryPop(out var next))
        {
            var value = next.Resolve();
            if (!seen.Add(value)) continue;
            if (value is PdfStream stream) { stream.Decode(); streams++; }
            if (value is PdfArray array) foreach (var item in array.Items) left.Push(item);
            if ((value as PdfDictionary ?? (value as PdfStream)?.Dictionary) is { } dict) foreach (var item in dict.Entries.Values) left.Push(item);
        }
        True(streams >= 4, $"{name}: {streams} streams");
        Equal("", string.Join("\n", doc.Warnings), name + ": warnings;");
    }

    /// <summary>To measure a text takes the drawing surface of a page. Where nothing is drawn on it, the page stays as it was.</summary>
    [Fact]
    public static void ASurfaceOnWhichNothingWasDrawnIsNoChange()
    {
        var font = new PdfFont(PdfFontFamily.Arimo.Regular, 12);
        foreach (var (change, takes) in new[] { Changes["a comment"], Changes["a page taken out"], Changes["a page turned"] })
        {
            var doc = PdfDocument.Open(Locked(takes));
            foreach (var page in doc.Pages)
            {
                True(page.Graphics.MeasureString("abc", font).Width > 0, "the width");
                using (page.CreateGraphics(PdfContentLayer.Under)) { }
            }
            change(doc);
            foreach (byte[] saved in new[] { doc.ToArray(), doc.ToArray() }) EveryStreamIsRead(TestOutput.Record(saved, "owner"), "nothing drawn");
            // What is drawn after that is drawn, and is a change.
            doc.Pages[0].Graphics.DrawLine(PdfPen.Black(), 0, 0, 9, 9);
            Assert.Contains("does not give: Modify.", Assert.Throws<PdfPasswordException>(() => doc.ToArray()).Message);
        }

        // In a file that somebody else tagged, a surface begins with a mark of its own.
        var tagged = new NuxPdf.Layout.Document { Title = "Title" };
        tagged.AddSection().AddParagraph("Text");
        var made = tagged.Render();
        made.Security.Encrypt("", "owner", Annotate);
        var opened = PdfDocument.Open(made.ToArray());
        _ = opened.Pages[0].Graphics;
        opened.ToArray();
        opened.Pages[0].Graphics.DrawLine(PdfPen.Black(), 0, 0, 9, 9);
        Assert.Throws<PdfPasswordException>(() => opened.ToArray());
    }

    /// <summary>The tags of an accessible document follow its pages, and that is part of taking a page out.</summary>
    [Fact]
    public static void AnAccessibleDocumentTakesNoMore()
    {
        var made = new NuxPdf.Layout.Document { Title = "The old mill", Language = "en" };
        var section = made.AddSection();
        for (int i = 0; i < 90; i++) section.AddParagraph($"Paragraph {i} of the report.");
        var pdf = made.Render();
        True(pdf.Pages.Count > 1, "more than one page");
        foreach (var (allowed, change) in new (PdfPermissions, Action<PdfDocument>)[]
        {
            (Assemble, doc => doc.RemovePage(0)),
            (Assemble, doc => doc.MovePage(1, 0)),
            (Assemble, doc => doc.Pages[0].Rotation = 90),
            (Annotate, Changes["a comment"].Change),
        })
        {
            pdf.Security.Encrypt("", "owner", allowed);
            var doc = PdfDocument.Open(pdf.ToArray());
            change(doc);
            Equal(allowed, PdfDocument.Open(TestOutput.Record(doc.ToArray(), "owner")).Security.Permissions);
            doc.Pages[0].Graphics.DrawLine(PdfPen.Black(), 0, 0, 9, 9);
            Assert.Contains("does not give: Modify", Assert.Throws<PdfPasswordException>(() => doc.ToArray()).Message);
        }
    }

    [Fact]
    public static void FieldsTakeOneOfTwoPermissions()
    {
        foreach (var allowed in new[] { Fill, Annotate, Fill | Modify })
        {
            var doc = PdfDocument.Open(Locked(allowed));
            doc.Form["name"].SetValue("Ada");
            Equal("Ada", PdfDocument.Open(doc.ToArray()).Form["name"].Value);
        }
        var refused = PdfDocument.Open(Locked(Modify | Assemble));
        refused.Form["name"].SetValue("Ada");
        Assert.Contains("does not give: FillForms or Annotate.", Assert.Throws<PdfPasswordException>(() => refused.ToArray()).Message);
    }

    [Theory]
    [InlineData(Modify | Assemble)]
    [InlineData(PdfPermissions.All)]
    [InlineData(Fill)]
    public static void TheProtectionIsNeverTakenOffOrReplaced(PdfPermissions allowed)
    {
        var doc = PdfDocument.Open(Locked(allowed));
        doc.Security.RemoveEncryption();
        Assert.Contains("RemoveEncryption was called", Assert.Throws<PdfPasswordException>(() => doc.ToArray()).Message);
        doc = PdfDocument.Open(Locked(allowed));
        doc.Security.Encrypt("", "mine", PdfPermissions.All);
        Assert.Contains("Encrypt was called", Assert.Throws<PdfPasswordException>(() => doc.ToArray()).Message);
        // Pages under another protection cannot come under this one without a word, and there is no call that would allow it.
        doc = PdfDocument.Open(Locked(allowed));
        doc.ImportPages(PdfDocument.Open(Locked(PdfPermissions.All & ~Print)));
        if (allowed != Fill) Assert.Contains("opened without its owner password", Assert.Throws<InvalidOperationException>(() => doc.ToArray()).Message);
    }

    [Fact]
    public static void PagesAreCopiedWhereCopyingIsPermitted()
    {
        var merged = PdfDocument.Merge(PdfDocument.Open(Locked(Copy)), new PdfDocument { Info = { Title = "x" } });
        Equal(3, merged.Pages.Count);
        // As with the owner password, the program says how the result is protected.
        Assert.Throws<InvalidOperationException>(() => merged.ToArray());
        merged.Security.RemoveEncryption();
        True(!PdfDocument.Open(merged.ToArray()).Security.WasEncrypted, "saved without protection");
        var target = new PdfDocument();
        target.AddPage().Graphics.DrawPage(PdfDocument.Open(Locked(Copy)).Pages[0], 0, 0, 100);

        var locked = PdfDocument.Open(Locked(PdfPermissions.All & ~Copy));
        foreach (var way in new Action[] { () => PdfDocument.Merge(locked), () => new PdfDocument().ImportPages(locked, 0, 1), () => target.Pages[0].Graphics.DrawPage(locked.Pages[0], 0, 0, 100), () => locked.Pages[0].ReadText() })
            Assert.Contains("it takes the permission CopyContent", Assert.Throws<PdfPasswordException>(way).Message);
        Assert.Throws<PdfPasswordException>(() => new PdfDocument().ImportPages(PdfDocument.Open(Locked(PdfPermissions.All, "user"), "user")));
    }

    /// <summary>/P of an AES-256 file can be changed by anyone. Where /Perms does not confirm it, it allows nothing.</summary>
    [Fact]
    public static void PermissionsThatAnyoneCanHaveChangedAllowNothing()
    {
        string text = System.Text.Encoding.Latin1.GetString(Uncompressed());
        int at = text.IndexOf("/Perms", StringComparison.Ordinal);
        byte[] without = System.Text.Encoding.Latin1.GetBytes(text.Remove(at, 6).Insert(at, "/Wrong"));
        var doc = PdfDocument.Open(without);
        Equal(PdfPermissions.All, doc.Security.Permissions);
        Assert.Throws<PdfPasswordException>(() => new PdfDocument().ImportPages(doc));
        Assert.Throws<PdfPasswordException>(() => doc.ToArray());

        static byte[] Uncompressed()
        {
            var doc = new PdfDocument { CompressObjects = false };
            doc.AddPage();
            doc.Security.Encrypt("", "owner");
            return doc.ToArray();
        }
    }

    // ---- files that qpdf protected -------------------------------------------------------------------------------------

    private static string Run(string program, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var error = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Equal(0, process.ExitCode, $"{program} {string.Join(' ', arguments)}: {output}{error.Result}");
        return output;
    }

    /// <summary>In every kind of encryption the owner password still opens what was saved without it, here, in qpdf and in another reader.</summary>
    [Fact]
    public static void AFileOfQpdfKeepsItsOwnerPassword()
    {
        try { Run("qpdf", "--version"); }
        catch (System.ComponentModel.Win32Exception) { Assert.Skip("qpdf is not installed."); }
        string folder = Directory.CreateTempSubdirectory("nuxpdf-").FullName;
        try
        {
            string plain = Path.Combine(folder, "plain.pdf"), locked = Path.Combine(folder, "locked.pdf"), stamped = Path.Combine(folder, "stamped.pdf");
            var made = PdfDocument.Open(Locked(PdfPermissions.All), "owner");
            made.Security.RemoveEncryption();
            made.Save(plain);
            foreach (string kind in Kinds)
            {
                string[] bits = kind switch { "RC4 40" => ["40"], "RC4 128" => ["128", "--use-aes=n"], "AES-128" => ["128", "--use-aes=y"], "AES-256, revision 5" => ["256", "--force-R5"], _ => ["256"] };
                foreach (bool allowed in new[] { true, false })
                {
                    string[] limit = allowed ? [] : kind == "RC4 40" ? ["--modify=n", "--extract=n"] : ["--modify=form", "--extract=n"];
                    Run("qpdf", ["--allow-weak-crypto", "--encrypt", "", "owner", .. bits, .. limit, "--", plain, locked]);
                    var doc = PdfDocument.Open(locked);
                    True(!doc.Security.HasOwnerAccess, kind);
                    var (algorithm, length, permissions) = (doc.Security.Algorithm, doc.Security.KeyLength, doc.Security.Permissions);
                    doc.Pages[0].Graphics.DrawString("PAID", new PdfFont(PdfFontFamily.Arimo.Regular, 30), PdfColor.Black, 50, 150);
                    if (!allowed)
                    {
                        Assert.Contains("Modify", Assert.Throws<PdfPasswordException>(() => doc.Save(stamped)).Message);
                        Assert.Contains("CopyContent", Assert.Throws<PdfPasswordException>(() => new PdfDocument().ImportPages(doc)).Message);
                        continue;
                    }
                    doc.Save(stamped);
                    Equal(3, PdfDocument.Merge(PdfDocument.Open(locked)).Pages.Count, kind);
                    var kept = PdfDocument.Open(stamped);
                    Equal((algorithm, length, permissions, false), (kept.Security.Algorithm, kept.Security.KeyLength, kept.Security.Permissions, kept.Security.HasOwnerAccess), kind);
                    True(PdfDocument.Open(stamped, "owner").Security.HasOwnerAccess, kind + ": the owner password");
                    Assert.Contains("Supplied password is owner password", Run("qpdf", "--password=owner", "--show-encryption", stamped));
                    Run("qpdf", "--password=owner", "--check", stamped);
                    Run("qpdf", "--check", stamped);
                    foreach (string password in new[] { "", "owner" }) Assert.Contains("PAID", IndependentReader.TextOf(File.ReadAllBytes(stamped), password));
                }
            }
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
