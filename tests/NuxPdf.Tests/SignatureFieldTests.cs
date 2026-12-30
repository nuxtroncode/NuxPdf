using NuxPdf;
using NuxPdf.IO;
using NuxPdf.Layout;
using NuxPdf.Objects;
using NuxPdf.Signing;
using Xunit;
using static TestSupport;

/// <summary>NUXPDF-254. Empty signature fields that others sign: in the layout, on a page of a file, several, and with a lock.</summary>
public static class SignatureFieldTests
{
    private static byte[] Contract(bool locks)
    {
        var doc = new Document { Title = "Contract", Language = "en", PdfUA = PdfUALevel.UA1 };
        var section = doc.AddSection();
        section.AddHeading("Contract");
        section.AddTextField("start", "Start of the lease");
        foreach (string who in new[] { "landlord", "tenant" })
        {
            var field = section.AddSignatureField(who, "Signature of the " + who);
            (field.Width, field.LocksForm) = (220, locks);
        }
        var pdf = doc.Render();
        Equal("", string.Join("; ", pdf.Warnings.Select(one => one.Message)));
        return TestOutput.Record(pdf.ToArray());
    }

    private static PdfDictionary FieldOf(byte[] file, string name) => PdfDocument.Open(file).Form![name].Dictionary;

    [Fact]
    public static void TwoPeopleSignOneAfterTheOtherInEitherOrder()
    {
        foreach (bool locks in new[] { false, true })
            foreach (string[] order in new[] { new[] { "landlord", "tenant" }, ["tenant", "landlord"] })
            {
                byte[] file = Contract(locks);
                var field = FieldOf(file, "tenant");
                Equal("Signature of the tenant", ((PdfString)field.Get("TU")!).ToText());
                Equal(locks, field.ContainsKey("Lock"));
                True(!field.ContainsKey("Kids") && field.GetName("Subtype") == "Widget", "field and place are one object");
                byte[] first = new PdfSigner(TestCertificates.Of("Anna Example")) { FieldName = order[0] }.Sign(file);
                byte[] both = TestOutput.Record(new PdfSigner(TestCertificates.Of("Ben Example")) { FieldName = order[1] }.Sign(first));
                True(both.AsSpan().StartsWith(file), "the bytes before");
                Equal(locks, PdfDocument.Open(both).Form!["start"].IsReadOnly);
                Equal("valid part, valid whole", SignatureReader.Read((both, ""))[0]);
                Assert.Throws<InvalidOperationException>(() => new PdfSigner(TestCertificates.Of("Ben Example")) { FieldName = order[0] }.Sign(both));
            }
    }

    [Fact]
    public static void AFieldIsPlacedOnATurnedPageOfAFile()
    {
        var made = new PdfDocument();
        made.AddPage().Rotation = 90;
        var doc = PdfDocument.Open(made.ToArray());
        doc.Pages[0].AddField(new PdfRect(60, 80, 200, 50), new SignatureField("office.stamp") { Description = "Signature of the office" });
        Equal(PdfFieldType.Signature, doc.Form!["office.stamp"].Type);
        byte[] saved = PdfDocument.Open(doc.ToArray()).ToArray();
        Equal(1, new PdfReader(saved).Trailer.GetDict("Root")!.GetDict("AcroForm")!.GetInt("SigFlags") & 3);
        byte[] signed = TestOutput.Record(new PdfSigner(TestCertificates.Of("Anna Example")) { FieldName = "office.stamp" }.Sign(saved));
        Equal("valid whole", SignatureReader.Read((signed, ""))[0]);
    }

    private static string StaysOpen(byte[] file, string name) =>
        string.Join(", ", FieldOf(file, name).GetDict("Lock")!.GetArray("Fields")!.Items.Select(item => ((PdfString)item.Resolve()).ToText()));

    /// <summary>What is not locked are the signature fields that the file has when it is saved.</summary>
    [Fact]
    public static void TheLockKnowsTheFieldsThatComeAndGo()
    {
        var doc = new PdfDocument();
        doc.AddPage().AddField(new PdfRect(50, 50, 200, 50), new SignatureField("a") { LocksForm = true });
        doc.AddPage().AddField(new PdfRect(50, 50, 200, 50), new SignatureField("b"));
        Equal("a, b", StaysOpen(doc.ToArray(), "a"));
        var other = new PdfDocument();
        other.AddPage().AddField(new PdfRect(50, 50, 200, 50), new SignatureField("c"));
        doc.ImportPages(other);
        doc.RemovePage(1);
        Equal("a, c", StaysOpen(doc.ToArray(), "a"));
    }

    private static PdfDocument Lease(bool locks = true, Action<PdfDictionary>? change = null)
    {
        var doc = new PdfDocument();
        var page = doc.AddPage();
        page.AddField(new PdfRect(50, 50, 200, 50), new SignatureField("landlord"));
        page.AddField(new PdfRect(50, 350, 200, 50), new SignatureField("tenant") { LocksForm = locks });
        page.AddField(new PdfRect(50, 150, 200, 20), new TextField("start"));
        doc = PdfDocument.Open(doc.ToArray());
        change?.Invoke(doc.Form!["tenant"].Dictionary);
        return doc;
    }

    private static void Lock(PdfDictionary field, string action, params string[] names)
    {
        var locks = new PdfDictionary { ["Fields"] = new PdfArray(names.Select(PdfString.FromText)) };
        locks.Set("Type", "SigFieldLock");
        locks.Set("Action", action);
        field["Lock"] = locks;
    }

    private static byte[] Signed(byte[] file, string name) => new PdfSigner(TestCertificates.Of("Anna Example")) { FieldName = name }.Sign(file);

    /// <summary>A field that is added to a file which has a lock can be signed after the one that locks, in every session.</summary>
    [Fact]
    public static void AFieldOfALaterSessionStaysOpen()
    {
        var later = Lease();
        later.Pages[0].AddField(new PdfRect(50, 450, 200, 50), new SignatureField("witness"));
        var last = PdfDocument.Open(later.ToArray());
        last.Pages[0].AddField(new PdfRect(50, 550, 200, 50), new SignatureField("notary") { LocksForm = true });
        byte[] file = last.ToArray();
        foreach (string name in new[] { "tenant", "notary" }) Equal("landlord, tenant, witness, notary", StaysOpen(file, name));
        foreach (string name in new[] { "tenant", "witness", "notary", "landlord" }) file = Signed(file, name);
        Equal("valid part, valid part, valid part, valid whole", SignatureReader.Read((file, ""))[0]);
        True(PdfDocument.Open(file).Form!["start"].IsReadOnly, "the start is locked");
    }

    /// <summary>In a merged file every signature field stays open until it is signed, whatever its name has become.</summary>
    [Fact]
    public static void TheLocksOfMergedFilesKnowTheNewNames()
    {
        // One file twice, which makes later copies of the same fields.
        var twice = Lease();
        var first = PdfDocument.Merge(twice, twice);
        // Merged once more before it was saved: what came has come from what came.
        var doc = PdfDocument.Merge(Lease(locks: false), first);
        byte[] file = doc.ToArray();
        var names = PdfDocument.Open(file).Form!.Fields.Where(field => field.Type == PdfFieldType.Signature).Select(field => field.Name).ToList();
        Equal(6, names.Count);
        foreach (string name in names.Where(name => FieldOf(file, name).ContainsKey("Lock"))) Equal(string.Join(", ", names), StaysOpen(file, name));
        // A second save says the same.
        Equal(string.Join(", ", names), StaysOpen(doc.ToArray(), names[^1]));
        foreach (string name in Enumerable.Reverse(names)) file = Signed(file, name);
        True(PdfDocument.Open(file).Form!.Fields.Where(field => field.Type == PdfFieldType.Text).All(field => field.IsReadOnly), "the rest is locked");
    }

    /// <summary>What somebody else's lock says stays, with the names that the fields have now.</summary>
    [Fact]
    public static void ALockOfSomebodyElseIsNotMadeWiderOrNarrower()
    {
        // Another signature field that is to be locked stays so, though the file gets one more.
        var doc = Lease(change: field => Lock(field, "Exclude", "tenant"));
        doc.Pages[0].AddField(new PdfRect(50, 450, 200, 50), new SignatureField("witness"));
        Equal("tenant", StaysOpen(doc.ToArray(), "tenant"));
        // So does the one that leaves another field open, and an own lock beside it knows all.
        doc = Lease(change: field => Lock(field, "Exclude", "landlord", "tenant", "start"));
        doc.Pages[0].AddField(new PdfRect(50, 450, 200, 50), new SignatureField("witness") { LocksForm = true });
        Equal("landlord, tenant, start", StaysOpen(doc.ToArray(), "tenant"));
        Equal("landlord, tenant, witness", StaysOpen(doc.ToArray(), "witness"));
        foreach (string action in new[] { "Include", "Exclude" })
        {
            var merged = PdfDocument.Merge(Lease(change: field => Lock(field, action, "start")), Lease(change: field => Lock(field, action, "start", "tenant")));
            for (int save = 0; save < 2; save++)
            {
                byte[] file = merged.ToArray();
                Equal("start; start_2, tenant_2", StaysOpen(file, "tenant") + "; " + StaysOpen(file, "tenant_2"));
                Equal(action, FieldOf(file, "tenant_2").GetDict("Lock")!.GetName("Action"));
            }
        }
        // What the lock says of permissions comes along.
        doc = Lease(change: field => field.GetDict("Lock")!.Set("P", 2L));
        doc.Pages[0].AddField(new PdfRect(50, 450, 200, 50), new SignatureField("witness"));
        byte[] with = doc.ToArray();
        Equal("landlord, tenant, witness; 2", StaysOpen(with, "tenant") + "; " + FieldOf(with, "tenant").GetDict("Lock")!.GetInt("P"));
    }

    /// <summary>The lock of a field that is signed is what was signed, whatever becomes of the file.</summary>
    [Fact]
    public static void TheLockOfASignedFieldIsLeftAsItIs()
    {
        var doc = PdfDocument.Open(Signed(Lease().ToArray(), "tenant"));
        doc.Pages[0].AddField(new PdfRect(50, 450, 200, 50), new SignatureField("witness"));
        Equal("landlord, tenant", StaysOpen(doc.ToArray(), "tenant"));
    }

    [Fact]
    public static void OnePlaceForOneNameAndNoneThatIsReadOnly()
    {
        var doc = new PdfDocument();
        var (page, field) = (doc.AddPage(), new SignatureField("a"));
        page.AddField(new PdfRect(50, 50, 200, 50), field);
        Assert.Throws<InvalidOperationException>(() => page.AddField(new PdfRect(50, 150, 200, 50), field));
        Assert.Throws<InvalidOperationException>(() => page.AddField(new PdfRect(50, 150, 200, 50), new TextField("a")));
        Assert.Throws<InvalidOperationException>(() => page.AddField(new PdfRect(50, 150, 200, 50), new SignatureField("b") { ReadOnly = true }));
        Equal(1, doc.Form!.Fields.Count);
        // On every page, as a text field can be.
        var flowing = new Document();
        flowing.AddSection().Header.AddSignatureField("x");
        flowing.Sections[0].AddParagraph("Page 1");
        flowing.Sections[0].AddPageBreak();
        flowing.Sections[0].AddParagraph("Page 2");
        True(Assert.Throws<InvalidOperationException>(flowing.Render).Message.Contains("has one place"), "says why");
    }
}

public static class SignatureFieldCostTests
{
    /// <summary>The lock is one for all of them, and is not made anew for each.</summary>
    [Fact]
    public static void ManyFieldsThatLockCostWhatTheyAre()
    {
        byte[] Many(int count)
        {
            var doc = new PdfDocument();
            var page = doc.AddPage();
            for (int i = 0; i < count; i++) page.AddField(new PdfRect(50, 50, 200, 50), new SignatureField("signer" + i) { LocksForm = true });
            return doc.ToArray();
        }
        Many(10);
        byte[] file = [];
        var (seconds, bytes) = ThreadCpu.Cost(() => file = Many(20_000));
        True(seconds < 5 && file.Length < 2_000_000, $"{seconds:0.0} s, {bytes >> 20} MB, a file of {file.Length} bytes");
    }
}
