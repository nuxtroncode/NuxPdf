using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using NuxPdf;
using NuxPdf.IO;
using NuxPdf.Objects;
using NuxPdf.Signing;
using Xunit;
using static SignedFiles;
using static TestSupport;

/// <summary>NUXPDF-255. What the check says of good files, of files that were changed afterwards, and of those that were made to deceive.</summary>
public static class PdfSignatureCheckerTests
{
    private const PdfSignatureChanges Usual = PdfSignatureChanges.Signatures | PdfSignatureChanges.Proofs;
    private const PdfSignatureChanges All = Usual | PdfSignatureChanges.Fields | PdfSignatureChanges.Comments | PdfSignatureChanges.Properties;

    private static PdfSignatureReport Check(byte[] file, PdfSignatureChanges accepted = Usual, X509Certificate2? root = null, X509Certificate2? clock = null)
    {
        var checker = new PdfSignatureChecker([root ?? Root]) { AcceptUnknownRevocation = true, AcceptedChanges = accepted };
        if (clock is not null) checker.TimestampRoots.Add(clock);
        return checker.Check(file);
    }

    private static void Good(byte[] file, string what, PdfSignatureChanges accepted = Usual, X509Certificate2? clock = null)
    {
        var report = Check(file, accepted, clock: clock);
        True(report.Problems.Count == 0, $"{what}: {string.Join(" | ", report.Problems)}");
        True(report.Signatures.All(one => one is { FitsTheBytes: PdfFinding.Yes, Trusted: PdfFinding.Yes, StrongAlgorithms: PdfFinding.Yes, ChangesPermitted: PdfFinding.Yes }), what + ": every fact is yes");
    }

    /// <summary>A file that must not pass, with everything accepted that can be, and a word of the reason.</summary>
    private static PdfSignatureReport Bad(byte[] file, string what, string reason = "", PdfSignatureChanges accepted = All)
    {
        var report = Check(file, accepted);
        True(report.Problems.Any(problem => problem.Contains(reason, StringComparison.Ordinal)), $"{what}: \"{reason}\" is not among: {string.Join(" | ", report.Problems)}");
        return report;
    }

    // ---- good files ----

    [Fact]
    public static void AGoodFileHasNoProblemsAndSaysWhoSigned()
    {
        byte[] once = ByAnna();
        Good(once, "signed once");
        var one = Assert.Single(Check(once).Signatures);
        Equal("anna", one.FieldName);
        Equal("Anna Example", one.Certificate!.GetNameInfo(X509NameType.SimpleName, false));
        Equal(once.Length, one.SignedLength, "bytes that are signed:");
        Equal(PdfSignatureChanges.None, one.Changes);
        True(one.ProvenTime is null && (DateTimeOffset.UtcNow - one.StatedTime!.Value).Duration() < TimeSpan.FromHours(1), "the time is stated and not proven");

        byte[] twice = new PdfSigner(Ben) { FieldName = "ben" }.Sign(once);
        Good(twice, "signed twice");
        var both = Check(twice).Signatures;
        Equal("anna ben", string.Join(' ', both.Select(each => each.FieldName)));
        Equal("Signatures None", string.Join(' ', both.Select(each => each.Changes)));
        True(twice.AsSpan(0, both[0].SignedLength).SequenceEqual(once), "what Anna signed is the file she had");
        Good(new PdfSigner(Ben) { Box = new PdfSignatureBox(1, new PdfRect(10, 10, 100, 40)) }.Sign(twice), "signed three times, in a new field that shows");
    }

    [Fact]
    public static void FilesMadeWithNuxPdfPass()
    {
        foreach (var version in new[] { false, true })
        {
            var doc = new NuxPdf.Layout.Document { Title = "Agreement", Language = "en", PdfUA = version ? PdfUALevel.UA1 : PdfUALevel.None };
            doc.AddSection().AddParagraph("Anna lets the garden shed to Ben.");
            byte[] file = doc.Render().ToArray();
            byte[] both = new PdfSigner(Ben) { Box = new PdfSignatureBox(0, new PdfRect(300, 300, 150, 50)) }.Sign(new PdfSigner(Anna) { Box = new PdfSignatureBox(0, new PdfRect(100, 300, 150, 50)) }.Sign(file));
            Good(both, "PDF/UA: " + version);
        }
    }

    [Fact]
    public static void WhatIsNotKnownIsAProblemUntilTheProgramSaysOtherwise()
    {
        byte[] file = ByAnna();
        var report = new PdfSignatureChecker([Root]).Check(file);
        Assert.Contains("withdrawn", Assert.Single(report.Problems));
        report = new PdfSignatureChecker([]) { AcceptUnknownRevocation = true }.Check(file);
        Equal(PdfFinding.Unknown, report.Signatures[0].Trusted, "without roots");
        Assert.Single(report.Problems);
        Assert.Contains("no signature", Assert.Single(Check(Unsigned()).Problems));
        Throws<ArgumentOutOfRangeException>(() => _ = new PdfSignatureChecker([]) { AcceptedChanges = PdfSignatureChanges.Other });
        Assert.NotEmpty(Check(Encoding.ASCII.GetBytes("no pdf")).Problems);
        Assert.NotEmpty(Check([]).Problems);
    }

    [Fact]
    public static void AProtectedFileIsCheckedWithItsPassword()
    {
        var doc = PdfDocument.Open(Unsigned());
        doc.Security.Encrypt("secret", "owner");
        byte[] signed = new PdfSigner(Ben) { FieldName = "ben", Password = "owner" }.Sign(new PdfSigner(Anna) { FieldName = "anna", Password = "owner" }.Sign(doc.ToArray()));
        var report = new PdfSignatureChecker([Root]) { AcceptUnknownRevocation = true, Password = "secret" }.Check(signed);
        True(report.Problems.Count == 0 && report.Signatures.Count == 2, string.Join(" | ", report.Problems));
        Throws<PdfPasswordException>(() => Check(signed));

        // Another save with other rights for who opens it. The words of the protection are the file's own.
        var reader = new PdfReader(signed, "secret", new PdfWarningLog(strict: true), noteKeysTwice: true);
        string all = Encoding.Latin1.GetString(signed);
        string entries = all[all.LastIndexOf(" obj", StringComparison.Ordinal)..];
        entries = entries[..entries.IndexOf("stream", StringComparison.Ordinal)];
        string without = System.Text.RegularExpressions.Regex.Match(entries, @"/Root.*?/Encrypt <<.*>> /ID ?\[[^\]]*\]", System.Text.RegularExpressions.RegexOptions.Singleline).Value;
        True(without.Length > 0, "the entries of the table");
        string Next(string more) => $"\nxref\n0 0\ntrailer\n<</Size {System.Text.RegularExpressions.Regex.Match(entries, @"/Size (\d+)").Groups[1].Value} /Prev {reader.LastTableAt} {more}>>\nstartxref\n{signed.Length + 1}\n%%EOF\n";
        PdfSignatureReport Later(string more) => new PdfSignatureChecker([Root]) { AcceptUnknownRevocation = true, Password = "secret", AcceptedChanges = All }.Check([.. signed, .. Encoding.Latin1.GetBytes(Next(more))]);
        True(Later(without).Problems.Count == 0, "the same protection: " + string.Join(" | ", Later(without).Problems));
        var other = Later(without.Replace("/Encrypt <<", "/Encrypt <</More 1 "));
        True(other.Problems.Any(problem => problem.Contains("protection of the file", StringComparison.Ordinal)), "another protection: " + string.Join(" | ", other.Problems));
    }

    // ---- what the programs of further signers write beside a signature ----

    [Fact]
    public static void OneRemarkBehindTheTableIsReadAndASecondIsNot()
    {
        byte[] file = ByAnna();
        string catalog = CatalogOf(file);
        byte[] With(string remark, byte[]? saved = null)
        {
            string text = Encoding.Latin1.GetString(saved ?? Saved(file, [(Catalog, catalog)]));
            int at = text.LastIndexOf("startxref", StringComparison.Ordinal);
            return Encoding.Latin1.GetBytes(text[..at] + remark + text[at..]);
        }
        Good(With("%Written by a program, version 1.0 (2 objects)\n"), "a remark");
        Good(With("%Written by a program\r\n"), "a remark with the other end of a line");
        Good(new PdfSigner(Ben).Sign(With("%Written by a program\n")), "a remark in a save that is signed too");
        foreach (string remark in new[] { "%one\n%two\n", "%one\n\n%two\n", "%caf\u00E9\n", "%a\u0000b\n", "%a\tb\n", "%" + new string('a', 250) + "\n", "%4 0 obj\n", "%4 0 obj<</Type /Page>>endobj\n", "%x endobj\n", "%x endstream\n", "%xref 0\n",
            "%startxref 5\n", "%trailer <</Root 4 0 R>>\n", "%%EOF\n", "% %%EOF\n", "%a /XRef b\n", "%PDF-1.7\n", "%FDF-1.2\n", "%!PS\n" }) Bad(With(remark), "a remark " + remark, "is ");
        // At any other place there is none, also not beside one that is allowed.
        string whole = Encoding.Latin1.GetString(With("%fine\n"));
        foreach (var (before, what) in new[] { ("trailer", "before the table ends"), ("<</Size", "inside the trailer"), ("%%EOF", "behind the number"), ("1 0 obj", "before an object") })
            Bad(Encoding.Latin1.GetBytes(whole.Insert(whole.LastIndexOf(before, StringComparison.Ordinal), "%x\n")), what, "");
        Bad(Encoding.Latin1.GetBytes(whole.Replace("\n%fine", " %fine")), "a remark behind the trailer in its line", "is hidden");
        Bad([.. Saved(file, [(Catalog, catalog)]), .. "%fine\n"u8], "a remark behind the end", "");
    }

    [Fact]
    public static void FontsForAFormWhoseFieldsHaveTheirOwnComeWithASignature()
    {
        const string Own = " /DA (/F1 12 Tf 0 g)";
        // The font for the box of a second signature, and a /DA for a form that had none.
        byte[] Later(byte[] file, string box = "")
        {
            string catalog = CatalogOf(file).Replace("9 0 R]", "9 0 R 40 0 R]").Replace("/F1 5 0 R>>", "/F1 5 0 R /F2 5 0 R>>").Replace("/SigFlags", "/DA (/F2 0 Tf 0 g) /SigFlags");
            return ByHand(file, new Wanted(Ben), [(Catalog, catalog), (Page, PageBody.Replace("10 0 R]", "10 0 R 40 0 R]")), (40, $"<</Type /Annot /Subtype /Widget /FT /Sig /T (third) /Rect [20 100 140 140] /P 3 0 R /V 31 0 R{box}>>")], number: 31);
        }
        byte[] Form(string amount, string ticked) => new PdfSigner(Anna) { FieldName = "anna" }.Sign(Unsigned(objects =>
        {
            objects[0] = objects[0].Replace(Own, "");
            objects[5] = objects[5][..^2] + amount + ">>";
            objects[6] = objects[6][..^2] + ticked + ">>";
        }));
        byte[] fine = Later(Form(Own, Own));
        Good(fine, "every field says itself in which font it is written");
        Equal(PdfSignatureChanges.Signatures, Check(fine).Signatures[0].Changes, "what was added:");
        byte[] asked = ByHand(Unsigned(objects =>
        {
            objects[0] = objects[0].Replace(Own, " /NeedAppearances true");
            for (int i = 5; i < 7; i++) objects[i] = objects[i][..^2] + Own + ">>";
        }), new Wanted(Anna), [(AnnaField, FieldOfAnna())]);
        foreach (var (file, what) in new[] { (Form(Own, ""), "a box to tick has no /DA"), (Form("", Own), "a text field has no /DA"), (asked, "viewers draw the fields") })
        {
            Equal(PdfSignatureChanges.Signatures | PdfSignatureChanges.Fields, Check(Later(file)).Signatures[0].Changes, what + ":");
            Assert.NotEmpty(Check(Later(file)).Problems);
        }
        // A field in two parts: the font is said by the field, or by each of the parts that show.
        byte[] Parts(string field, string part) => ByHand(Saved(Unsigned(), [(Catalog, Contract()[0].Replace(Own, "").Replace("[6 0 R 7 0 R", "[50 0 R")), (50, $"<</FT /Tx /T (whole) /Kids [6 0 R 7 0 R]{field}>>"),
            (Amount, $"<</Type /Annot /Subtype /Widget /Parent 50 0 R /Rect [20 200 120 220] /P 3 0 R{part}>>"), (Ticked, $"<</Type /Annot /Subtype /Widget /Parent 50 0 R /Rect [20 160 120 180] /P 3 0 R{part}>>")]), new Wanted(Anna), [(AnnaField, FieldOfAnna())]);
        Equal("Signatures", Check(Later(Parts(Own, ""))).Signatures[0].Changes.ToString(), "the field says it:");
        Equal("Signatures", Check(Later(Parts("", Own))).Signatures[0].Changes.ToString(), "its parts say it:");
        Equal("Signatures, Fields", Check(Later(Parts("", ""))).Signatures[0].Changes.ToString(), "nobody says it:");
        // The fonts that were there stay what they were.
        byte[] other = Form(Own, Own);
        Bad(Saved(other, [(Catalog, CatalogOf(other).Replace("/F1 5 0 R>>", "/F1 50 0 R>>")), (50, "<</Type /Font /Subtype /Type1 /BaseFont /Courier>>")]), "another font by the same name", Changed);
        Bad(Saved(other, [(Catalog, CatalogOf(other).Replace("/SigFlags", "/NeedAppearances true /SigFlags"))]), "viewers are asked to draw the fields", Changed);
    }

    [Theory]
    [InlineData("the form")]
    [InlineData("a field")]
    [InlineData("the field above")]
    [InlineData("a widget outside the form")]
    [InlineData("a signature field")]
    [InlineData("a text box")]
    public static void ANameThatIsInUseAlreadyIsNotAddedUnseen(string place)
    {
        const string Own = " /DA (/F1 12 Tf 0 g)", Foreign = "<</Type /Font /Subtype /Type1 /BaseFont /Courier>>";
        // A field says a font that the form has, and all others too. What is tried stands in one more place.
        byte[] Signed(string da, string more = "")
        {
            string At(string where) => place == where ? $" /DA {da}" : Own;
            return ByHand(Saved(Unsigned(), [(Catalog, Contract()[0].Replace(Own, place == "the form" ? $" /DA {da}" : "").Replace("[6 0 R 7 0 R", "[6 0 R 50 0 R").Replace("/DR <</Font <<", "/DR <</Font <</F#C3#A9 5 0 R ")),
                (Amount, AmountBody[..^2] + At("a field") + ">>"), (50, $"<</FT /Btn /T (over) /Kids [7 0 R]{At("the field above")}>>"), (Ticked, $"<</Type /Annot /Subtype /Widget /Parent 50 0 R /Rect [20 160 40 180] /P 3 0 R>>"),
                (BenField, BenBody[..^2] + (place == "a signature field" ? $" /DA {da}" : "") + ">>"), (Page, PageBody.Replace("10 0 R]", "10 0 R 51 0 R 52 0 R]")),
                (51, $"<</Type /Annot /Subtype /Widget /FT /Tx /T (loose) /Rect [1 1 9 9] /P 3 0 R{At("a widget outside the form")}>>"),
                (52, $"<</Type /Annot /Subtype /FreeText /Contents (x) /Rect [1 1 9 9] /P 3 0 R{At("a text box")}{more}>>")]), new Wanted(Anna), [(AnnaField, FieldOfAnna())]);
        }
        PdfSignatureChanges Added(byte[] file, string name, string kind = "Font")
        {
            string catalog = CatalogOf(file);
            string grown = kind == "Font" ? catalog.Replace("/F1 5 0 R>>", $"/F1 5 0 R /{name} 53 0 R>>") : catalog.Replace("/DR <<", $"/DR <</{kind} <</{name} 53 0 R>> ");
            Assert.NotEqual(catalog, grown);
            var report = Check(Saved(file, [(Catalog, grown), (53, Foreign)]));
            Equal(report.Signatures[0].Changes == PdfSignatureChanges.None, report.Problems.Count == 0, "a problem goes with a change:");
            return report.Signatures[0].Changes;
        }

        // The same name, however it is written, also beside one that the form has.
        foreach (string da in new[] { "(/F9 12 Tf 0 g)", "(/F#39 12 Tf 0 g)", "(/#469 12 Tf)", "(/f9 12 Tf)", "(F9 12 Tf)", "(/F9)", "(/F 9 /F9)", "(/F\\0719 /F9 1 Tf)", "<2F4639203132205466>", "<FEFF002F004600390020003100320020005400660020>", "/F9", "[(/F9)]", "(/F1 12 Tf /F9 12 Tf)", "(/F1 12 Tf /F9 gs)", "(/F1 12 Tf %F9)" })
            Equal(PdfSignatureChanges.Fields, Added(Signed(da), "F9"), da);
        byte[] plain = Signed("(/F1 12 Tf /CS0 cs 0 g)");
        foreach (string name in new[] { "F9", "F2", "Helv", "F11", "CS1" }) Equal(PdfSignatureChanges.None, Added(plain, name), "nobody uses " + name);
        foreach (string name in new[] { "CS0", "cs0", "C#53#30" }) Equal(PdfSignatureChanges.Fields, Added(plain, name, "ColorSpace"), "a color space: " + name);
        Equal(PdfSignatureChanges.None, Added(plain, "CS1", "ColorSpace"), "a color space that nobody uses:");
        Equal(PdfSignatureChanges.Fields, Added(plain, "f1"), "a name that is nearly the same as one that is used:");
        Equal(PdfSignatureChanges.Fields, Added(plain, "#ff"), "a name without a letter that can be read:");
        // The font of a field is missing in the form, so a viewer takes another, and nobody knows which. What is no field is drawn by its own words.
        if (place is "a field" or "the field above" or "a widget outside the form")
        {
            // Nor where the words cannot be read in one way only.
            foreach (string da in new[] { "(/F9 12 Tf 0 g)", "(/F1 12 Tf /F1 Tf)", "(/F1 12 Tf \\(a\\) x)", "(%/F1 12 Tf)", "(/F\\351 12 Tf)", "()" }) Equal(PdfSignatureChanges.Fields, Added(Signed(da), "Other"), "a font for a field that says " + da);
        }
        else Equal(PdfSignatureChanges.None, Added(Signed("(/F9 12 Tf 0 g)"), "Other"), "another font:");
        // Resources of the box itself stay as they are, and do not hide that the form gets the name.
        if (place == "a text box") Equal(PdfSignatureChanges.Fields, Added(Signed("(/F9 12 Tf 0 g)", " /DR <</Font <</F9 5 0 R>>>>"), "F9"), "resources of its own:");
        // The kind of the entry that is added has no names in it.
        string more = CatalogOf(plain);
        Equal(PdfSignatureChanges.None, Check(Saved(plain, [(Catalog, more.Replace("/DR <<", "/DR <</ProcSet [/PDF /Text] "))])).Signatures[0].Changes, "the list of old printers:");
        Equal(PdfSignatureChanges.Fields, Check(Saved(plain, [(Catalog, more.Replace("/DR <<", "/DR <</Other [/F1] "))])).Signatures[0].Changes, "an entry that is no list of names:");
    }

    private static string Packet(string more = "", string title = "Contract", string by = "One", string date = "2026-01-01", string attributes = "", string id = "uuid:1") => "<?xpacket begin=\"\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?><x:xmpmeta xmlns:x=\"adobe:ns:meta/\" x:xmptk=\"" + by + "\">"
        + "<rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"><rdf:Description rdf:about=\"\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\" xmlns:pdf=\"http://ns.adobe.com/pdf/1.3/\" xmlns:xmpMM=\"http://ns.adobe.com/xap/1.0/mm/\""
        + $" xmlns:pdfaid=\"http://www.aiim.org/pdfa/ns/id/\" xmlns:pdfuaid=\"http://www.aiim.org/pdfua/ns/id/\"{attributes}><dc:title><rdf:Alt><rdf:li xml:lang=\"x-default\">{title}</rdf:li></rdf:Alt></dc:title><xmp:ModifyDate>{date}</xmp:ModifyDate>\n"
        + $"<xmp:MetadataDate>{date}</xmp:MetadataDate><pdf:Producer>{by}</pdf:Producer><xmpMM:InstanceID>{id}</xmpMM:InstanceID>{more}</rdf:Description></rdf:RDF></x:xmpmeta><?xpacket end=\"w\"?>";

    [Fact]
    public static void TheDateOfASaveAndItsProgramAreNoChange()
    {
        const string Before = "/Title (Contract) /Author (Anna) /Producer (One) /ModDate (D:20260101)";
        byte[] file = ByAnna(objects => objects[Info - 1] = $"<<{Before}>>");
        void Same(string info) => Equal("None 0", Check(Saved(file, [(Info, $"<<{info}>>")])) is var report ? report.Signatures[0].Changes + " " + report.Problems.Count : "", info);
        void Other(string info)
        {
            byte[] later = Saved(file, [(Info, $"<<{info}>>")]);
            Equal(PdfSignatureChanges.Properties, Check(later).Signatures[0].Changes, info);
            Assert.NotEmpty(Check(later).Problems);
        }
        Same(Before.Replace("One", "Two").Replace("D:20260101", "D:20260202"));
        Same("/Title (Contract) /Author (Anna)");
        foreach (var (old, now) in new[] { ("(Contract)", "(Contrast)"), ("(Anna)", "(Ben)"), ("/Author (Anna)", ""), ("/Author", "/Subject (x) /Author"), ("/Author", "/Keywords (x) /Author"), ("/Author", "/CreationDate (D:2026) /Author"), ("/Author", "/Creator (x) /Author"),
            ("/Author", "/More (x) /Author"), ("(One)", "<</A (x)>>"), ("(D:20260101)", "[(x)]") })
        {
            Other(Before.Replace(old, now));
            Other(Before.Replace("20260101", "20260202").Replace("/Producer (One)", "/Producer (Two)").Replace(old.Replace("0101", "0202").Replace("One", "Two"), now));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void TheXmpOfASaveMayHaveAnotherDateAndProgram(bool packed)
    {
        string Stream(string packet, string entries = "/Type /Metadata /Subtype /XML")
        {
            byte[] data = Encoding.UTF8.GetBytes(packet);
            if (!packed) return RawPdf.Stream(entries, data);
            using var made = new MemoryStream();
            using (var zip = new System.IO.Compression.ZLibStream(made, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true)) zip.Write(data);
            return RawPdf.Stream(entries + " /Filter /FlateDecode", made.ToArray());
        }
        const int Said = 50;
        byte[] Signed(string packet) => ByHand(Saved(Unsigned(), [(Catalog, Contract()[0][..^2] + " /Metadata 50 0 R>>"), (Said, Stream(packet))]), new Wanted(Anna), [(AnnaField, FieldOfAnna())]);
        byte[] file = Signed(Packet());
        void Same(string now) => Good(Saved(file, [(Said, Stream(now))]), now);
        void Other(string stream, string what)
        {
            byte[] later = Saved(file, [(Said, stream)]);
            Equal(PdfSignatureChanges.Properties, Check(later).Signatures[0].Changes, what);
            Assert.NotEmpty(Check(later).Problems);
        }
        Same(Packet(by: "Two", date: "2026-02-02", id: "uuid:2"));
        Equal(PdfSignatureChanges.None, Check(Saved(file, [(Said, Stream(Packet(by: "Two")))])).Signatures[0].Changes, "nothing is said of it:");
        // The same in a description of its own, or as an attribute, or gone.
        Same(Packet().Replace("<pdf:Producer>One</pdf:Producer>", "").Replace("</rdf:RDF>", "<rdf:Description rdf:about=\"\" xmlns:p=\"http://ns.adobe.com/pdf/1.3/\"><p:Producer>Two</p:Producer></rdf:Description></rdf:RDF>"));
        Same(Packet(attributes: " pdf:Producer=\"Two\""));
        Same(Packet() + "\n   ");
        string later = "2026-02-02";
        foreach (string date in new[] { "2026-01-01", later })
        {
            Other(Stream(Packet(date: date, title: "Contrast")), "a title");
            Other(Stream(Packet(date: date).Replace("x-default", "de")), "a language");
            foreach (string more in new[] { "<dc:creator><rdf:Seq><rdf:li>Ben</rdf:li></rdf:Seq></dc:creator>", "<dc:description>x</dc:description>", "<pdf:Keywords>x</pdf:Keywords>", "<dc:language>de</dc:language>", "<xmp:CreateDate>2026</xmp:CreateDate>", "<xmpMM:DocumentID>x</xmpMM:DocumentID>",
                "<pdfaid:part>2</pdfaid:part>", "<pdfuaid:part>1</pdfuaid:part>", "<pdf:Producer><rdf:Alt><rdf:li>x</rdf:li></rdf:Alt></pdf:Producer>", "<pdf:Producer xml:lang=\"de\">x</pdf:Producer>", "<dc:Producer>x</dc:Producer>", "<dc:x><pdf:Producer>x</pdf:Producer></dc:x>", "x" })
                Other(Stream(Packet(more, date: date)), more);
            Other(Stream(Packet(date: date, attributes: " pdfaid:part=\"2\"")), "a claim as an attribute");
        }
        // A claim that is gone, or another one.
        byte[] claims = Signed(Packet("<pdfaid:part>2</pdfaid:part>"));
        foreach (string now in new[] { Packet(), Packet("<pdfaid:part>3</pdfaid:part>") }) Equal(PdfSignatureChanges.Properties, Check(Saved(claims, [(Said, Stream(now))])).Signatures[0].Changes, "the claim of PDF/A:");
        // The names count where XMP has them, and not deeper in what a property says.
        foreach (string deeper in new[] { "<dc:x><pdf:Producer>One</pdf:Producer></dc:x>", "<dc:x pdf:Producer=\"One\"/>", "<dc:x rdf:parseType=\"Resource\"><rdf:Description><pdf:Producer>One</pdf:Producer></rdf:Description></dc:x>" })
            Equal(PdfSignatureChanges.Properties, Check(Saved(Signed(Packet(deeper)), [(Said, Stream(Packet(deeper.Replace("One", "Two"))))])).Signatures[0].Changes, deeper);
        // What cannot be read is not the same.
        Other(Stream(Packet(by: "Two")[..^40]), "a packet that is cut");
        Other(Stream("<!DOCTYPE a [<!ENTITY b \"c\">]>" + Packet(by: "Two")), "a packet with a declaration");
        Other(Stream(Packet(by: "Two").Replace("<x:xmp", "<?other x?><x:xmp")), "an instruction for another program");
        Other(Stream(Packet(by: new string('a', 1_100_000))), "a very long packet");
        Other(Stream(Packet(string.Concat(Enumerable.Repeat("<a>", 100_000)) + string.Concat(Enumerable.Repeat("</a>", 100_000)))), "a deep packet");
        Other(Stream(Packet(by: "Two"), "/Type /Metadata /Subtype /XML /More (x)"), "a packet with another entry");
        if (packed)
        {
            string two = Stream(Packet(by: "Two"));
            int end = two.LastIndexOf("\nendstream", StringComparison.Ordinal) - 1;
            Other(two[..end] + (char)(two[end] ^ 1) + two[(end + 1)..], "data whose sum is wrong");
            Other(two.Replace("/Filter /FlateDecode", "/Filter /FlateDecode /DecodeParms <</Predictor 0>>"), "data with a parameter that the format does not have");
        }
        if (packed) Other(RawPdf.Stream("/Type /Metadata /Subtype /XML /Filter /FlateDecode", Encoding.ASCII.GetBytes("no packed data")), "data that cannot be unpacked");
    }

    /// <summary>NUXPDF-327. Signing a protected file writes the objects on the way to the catalog again, and they are only references. What they lead to has to be the same catalog.</summary>
    [Fact]
    public static void ReferencesOnTheWayToTheCatalogCanBeWrittenAgain()
    {
        const string Way = "/Root 40 0 R /Info 13 0 R";
        byte[] unsigned = RawPdf.Build(Way, [.. Contract(), .. Enumerable.Repeat("null", 39 - Contract().Length), "41 0 R", "42 0 R", "1 0 R"]);
        byte[] file = new PdfSigner(Anna) { FieldName = "anna" }.Sign(unsigned);
        string catalog = CatalogOf(file);
        (int, string)[] way = [(40, "41 0 R"), (41, "42 0 R"), (42, "1 0 R")];
        Good(file, "as it was signed");
        Good(Saved(file, [.. way, (Catalog, catalog)], trailer: Way), "written again");
        Good(new PdfSigner(Ben) { FieldName = "ben" }.Sign(Saved(file, [.. way, (Catalog, catalog)], trailer: Way)), "and signed");

        Bad(Saved(file, [way[0], way[1], (42, "50 0 R"), (50, catalog)], trailer: Way), "a copy of the catalog", "another catalog");
        Bad(Saved(file, [.. way, (Catalog, "50 0 R"), (50, catalog)], trailer: Way), "the catalog leads to a copy", "another catalog");
        Bad(Saved(file, [.. way, (Catalog, catalog[..^2] + " /OpenAction [3 0 R /Fit]>>")], trailer: Way), "an entry was added", "/OpenAction");
        Bad(Saved(file, [(3, "50 0 R"), (50, "51 0 R"), (51, PageBody)], trailer: Way), "a page behind references");
        Bad(Saved(file, [.. way, (50, PageBody)], trailer: Way), "a page that nothing leads to", "nothing in the document leads to it");
    }

    [Fact]
    public static void AGrownTableAndAPageWithoutItsNameAreRefused()
    {
        byte[] file = ByAnna();
        string catalog = CatalogOf(file);
        long had = new PdfReader(file).Trailer.GetInt("Size");
        Good(Saved(file, [(Catalog, catalog)], size: (int)had + 1000), "a table that leaves room");
        Bad(Saved(file, [(Catalog, catalog)], size: (int)had + 1001), "a table for a few more", "the last one is");
        Bad(Saved(file, [(Catalog, catalog)], size: int.MaxValue), "a table for two billion objects", "the last one is");
        // Step by step, each save may only keep what the one before it had.
        Bad(Saved(Saved(file, [(Catalog, catalog)], size: (int)had + 1000), [(Catalog, catalog)], size: (int)had + 2001), "a table that grows in steps", "the last one is");
        foreach (string page in new[] { "<</MediaBox [0 0 300 300] /Contents 4 0 R>>", "<</Contents 4 0 R /MediaBox [0 0 9 9] /Parent 2 0 R>>" }) Bad(Saved(file, [(50, page)]), page, "nothing in the document leads to it");

        // One number before the word is enough, whatever stands between it and another.
        foreach (string hidden in new[] { "4%x\n0 obj", "4 (x) 0 obj <<", "4%x\n0 objfalse", "4\u00000 obj", "4,0 obj", "4 0obj", "4 x 0\nobj[", "0 obj/A", "4%x\n0 objnull", "4 x 0 objtrue" })
            Bad(Saved(file, [(Catalog, catalog[..^2] + " /DSS <</Certs [50 0 R]>>>>"), (50, RawPdf.Stream("", Encoding.Latin1.GetBytes(hidden)))]), hidden, "is hidden");
        Good(Saved(file, [(Catalog, catalog[..^2] + " /DSS <</Certs [50 0 R]>>>>"), (50, RawPdf.Stream("", Encoding.Latin1.GetBytes("page 3 has 2 objects, and an obj.")))]), "words about objects");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void ANewCommentMayBringItsTag(bool kids)
    {
        static void Good(byte[] saved, string what) => Equal(0, Check(saved, All).Problems.Count, what + ": " + string.Join(" | ", Check(saved, All).Problems));
        // Tags with one paragraph, whose number is 0. The tree of numbers has its list itself or in a part.
        string tree = "<</Type /StructTreeRoot /K 101 0 R /ParentTree 102 0 R /ParentTreeNextKey 1>>", numbers = kids ? "<</Kids [103 0 R]>>" : "<</Nums [0 [101 0 R]]>>";
        const string Part = "<</Limits [0 0] /Nums [0 [101 0 R]]>>";
        byte[] file = Saved(Unsigned(), [(Catalog, Contract()[0][..^2] + " /StructTreeRoot 100 0 R /MarkInfo <</Marked true>>>>"), (100, tree), (101, "<</S /P /P 100 0 R /Pg 3 0 R /K 0>>"), (102, numbers), (103, Part)], size: 104);
        file = ByHand(file, new Wanted(Anna), [(AnnaField, FieldOfAnna())]);

        string page = Commented[0].Item2[..^2] + " /Tabs /S>>", comment = Commented[1].Item2[..^2] + " /StructParent 1>>", tag = "<</S /Annot /P 100 0 R /Pg 3 0 R /K <</Type /OBJR /Obj 40 0 R /Pg 3 0 R>>>>";
        string grown = tree.Replace("101 0 R", "[101 0 R 110 0 R]").Replace("NextKey 1", "NextKey 2");
        string Grown(string pairs) => kids ? numbers.Replace("]", " 111 0 R]") : numbers.Replace("]]", $"] {pairs}]");
        byte[] Later(string? itsTag = null, string? itsComment = null, string? root = null, string pairs = "1 110 0 R", string? limits = null, string? first = null, string? onPage = null, params (int, string)[] more) =>
            Saved(file, [(Page, onPage ?? page), (40, itsComment ?? comment), (100, root ?? grown), (102, Grown(pairs)), (110, itsTag ?? tag), .. kids ? new[] { (111, $"<</Limits {limits ?? "[1 1]"} /Nums [{pairs}]>>") } : [], .. first is null ? [] : new[] { (101, first) }, .. more], size: 112);

        Good(Later(), "a comment with its tag");
        Good(Later(tag.Replace("/K <<", "/K [<<").Replace(">>>>", ">>]>>")), "the same in a list");
        Equal(PdfSignatureChanges.Comments, Check(Later()).Signatures[0].Changes, "what was added:");
        Assert.NotEmpty(Check(Later()).Problems);

        // Tags that were there stay, and new ones are for new comments.
        const string Tags = "The tags for screen readers";
        Bad(Later(first: "<</S /H1 /P 100 0 R /Pg 3 0 R /K 0>>"), "a tag that is another one now", Tags);
        Bad(Later(root: grown.Replace("101 0 R ", "")), "a tag that is gone", Tags);
        Bad(Later(root: grown.Replace("101 0 R 110 0 R", "110 0 R 101 0 R")), "another order", Tags);
        Bad(Later(root: grown[..^2] + " /RoleMap <</P /H1>>>>"), "tags that mean something else", Tags);
        foreach (string other in new[] { tag.Replace("40 0 R", "10 0 R"), tag.Replace("40 0 R", "6 0 R"), tag.Replace("/Annot", "/P"), tag.Replace("/Annot", "/Form"), tag.Replace("/K <<", "/K [0 <<").Replace(">>>>", ">>]>>"), tag.Replace("/Pg 3 0 R /K", "/Pg 3 0 R /ActualText (900 euros) /K"),
            tag.Replace("/P 100 0 R", "/P 101 0 R"), tag.Replace("OBJR", "MCR") }) Bad(Later(other), other, Tags);
        // The number is new, and is that of the comment.
        Bad(Later(pairs: "0 110 0 R", limits: "[0 0]", itsComment: comment.Replace("Parent 1", "Parent 0")), "the number of another tag", Tags);
        Bad(Later(pairs: "2 110 0 R", limits: "[2 2]"), "the number of nothing", Tags);
        Bad(Later(pairs: "1 110 0 R 1 110 0 R"), "a number twice", Tags);
        Bad(Later(pairs: "1 110 0 R 2"), "a number without a tag", Tags);
        Bad(Later(pairs: "1 101 0 R"), "a number that leads to another tag", Tags);
        // The numbers go on where the file says, and where they are. One of the two can be wrong.
        foreach (var (says, last, tried, fine) in new[] { (5, 0, 1, false), (5, 0, 5, true), (0, 3, 1, false), (0, 3, 4, true), (0, 3, 3, false) })
        {
            string list = $"[0 [101 0 R]{(last > 0 ? $" {last} 101 0 R" : "")}]", start = tree.Replace("NextKey 1", $"NextKey {says}"), body = kids ? $"<</Kids [103 0 R]>>" : $"<</Nums {list}>>", more = $"{tried} 110 0 R";
            byte[] other = Saved(Unsigned(), [(Catalog, Contract()[0][..^2] + " /StructTreeRoot 100 0 R>>"), (100, start), (101, "<</S /P /P 100 0 R /Pg 3 0 R /K 0>>"), (102, body), (103, $"<</Limits [0 {last}] /Nums {list}>>")], size: 104);
            other = Saved(ByHand(other, new Wanted(Anna), [(AnnaField, FieldOfAnna())]), [(Page, page), (40, comment.Replace("Parent 1", $"Parent {tried}")), (100, start.Replace("101 0 R", "[101 0 R 110 0 R]").Replace($"NextKey {says}", $"NextKey {Math.Max(says, tried + 1)}")),
                (102, kids ? "<</Kids [103 0 R 111 0 R]>>" : body.Replace("]>>", $" {more}]>>")), (110, tag), .. kids ? new[] { (111, $"<</Limits [{tried} {tried}] /Nums [{more}]>>") } : []], size: 112);
            if (fine) Good(other, $"says {says}, last {last}, new {tried}");
            else Bad(other, $"says {says}, last {last}, new {tried}", Tags);
        }
        if (kids) Bad(Later(limits: "[1 2]"), "a part that says it has a number more", Tags);
        if (kids) Bad(Later(limits: "[0 1]"), "a part that says it has the first number too", Tags);
        // The order of the tab key goes with something new on that page, and a comment alone brings no tags for anything else.
        Bad(Saved(file, [(Page, PageBody[..^2] + " /Tabs /S>>")], size: 112), "the order of the tab key alone", Changed);
        Bad(Saved(file, [(Page, page), (40, comment), (Second, Contract()[Second - 1][..^2] + " /Tabs /S>>")], size: 112), "the order on another page", Changed);
        Bad(Saved(file, [(100, tree.Replace("NextKey 1", "NextKey 2"))], size: 112), "a number without a comment", Tags);
    }

    // ---- what is allowed ----

    private static readonly (int, string)[] Filled = [(Amount, AmountBody.Replace("(100)", "(200)")), (Looks, Look("200"))];
    private static readonly (int, string)[] Commented = [(Page, PageBody.Replace("10 0 R]", "10 0 R 40 0 R]")), (40, "<</Type /Annot /Subtype /FreeText /Contents (Paid) /Rect [20 250 200 280] /DA (/F1 12 Tf 0 g)>>")];

    [Theory]
    // Level of the certification (0: none), what is added, and whether that is permitted.
    [InlineData(0, "fields", PdfFinding.Yes)]
    [InlineData(0, "comments", PdfFinding.Unknown)]
    [InlineData(1, "fields", PdfFinding.No)]
    [InlineData(1, "comments", PdfFinding.No)]
    [InlineData(1, "signature", PdfFinding.No)]
    [InlineData(2, "fields", PdfFinding.Yes)]
    [InlineData(2, "comments", PdfFinding.No)]
    [InlineData(2, "signature", PdfFinding.Yes)]
    [InlineData(3, "fields", PdfFinding.Yes)]
    [InlineData(3, "comments", PdfFinding.Yes)]
    [InlineData(-1, "comments", PdfFinding.No)]     // no number: as 2
    [InlineData(-1, "fields", PdfFinding.Yes)]
    [InlineData(7, "fields", PdfFinding.Unknown)]
    [InlineData(3, "title", PdfFinding.Unknown)]
    [InlineData(2, "new field", PdfFinding.Unknown)]
    [InlineData(0, "new field", PdfFinding.Yes)]
    public static void WhatACertificationAllowsIsHeld(int level, string what, PdfFinding expected)
    {
        byte[] file = level == 0 ? ByAnna() : Certified(level < 0 ? null : level);
        Equal(0, Check(file).Problems.Count, "problems before:");
        var (now, kind) = what switch
        {
            "fields" => (Saved(file, Filled), PdfSignatureChanges.Fields),
            "comments" => (Saved(file, Commented), PdfSignatureChanges.Comments),
            "title" => (Saved(file, [(Info, "<</Title (Another title)>>")]), PdfSignatureChanges.Properties),
            "signature" => (ByHand(file, new Wanted(Ben), [(BenField, BenBody[..^2] + " /V 31 0 R>>")], number: 31), PdfSignatureChanges.Signatures),
            _ => (ByHand(file, new Wanted(Ben), [(Catalog, Encoding.Latin1.GetString(file).Contains("DocMDP") ? Contract()[0].Replace("9 0 R]", "9 0 R 42 0 R]")[..^2] + " /Perms <</DocMDP 30 0 R>>>>" : CatalogOf(file).Replace("9 0 R]", "9 0 R 42 0 R]")),
                (Page, PageBody.Replace("10 0 R]", "10 0 R 42 0 R]")), (42, "<</Type /Annot /Subtype /Widget /FT /Sig /T (third) /Rect [160 100 280 140] /P 3 0 R /V 31 0 R>>")], number: 31), PdfSignatureChanges.Signatures),
        };
        // What nobody can read is not compared.
        if (level == 7) kind = PdfSignatureChanges.None;
        var anna = Check(now, All).Signatures.Single(one => one.FieldName == "anna");
        Equal(kind + " " + expected, (anna.Changes & ~PdfSignatureChanges.Other) + " " + anna.ChangesPermitted, string.Join(" | ", anna.Problems));
        // Where the signature says nothing of comments and properties, it is for the program to say, and here it accepts them.
        bool fine = expected == PdfFinding.Yes || expected == PdfFinding.Unknown && what is "comments" or "title";
        Equal(fine, anna.Problems.Count == 0, "no problem where it is accepted and permitted:");
        // What the program does not accept is a problem all the same.
        if (kind != PdfSignatureChanges.Signatures) Assert.NotEmpty(Check(now).Problems);
    }

    [Fact]
    public static void LockedFieldsAreHeld()
    {
        foreach (var (locks, held) in new[] { ("/Action /All", true), ("/Action /Include /Fields [(amount)]", true), ("/Action /Exclude /Fields [(ben)]", true), ("/Action /Include /Fields [(agreed)]", false), ("/Action /Exclude /Fields [(amount)]", false), ("/Action /Sometimes", true) })
        {
            byte[] file = Locking(locks);
            Equal(0, Check(file).Problems.Count, "problems before:");
            Equal(held, Check(Saved(file, Filled), All).Problems.Count > 0, locks + ", amount changed:");
        }
    }

    [Fact]
    public static void AFieldThatLocksOthersWhenItIsSignedPasses()
    {
        byte[] file = Unsigned(objects => objects[BenField - 1] = BenBody[..^2] + " /Lock <</Type /SigFieldLock /Action /Exclude /Fields [(anna)]>>>>");
        byte[] both = new PdfSigner(Ben) { FieldName = "ben" }.Sign(new PdfSigner(Anna) { FieldName = "anna" }.Sign(file));
        Good(both, "Ben locks the form");
        Bad(Saved(both, [(Amount, AmountBody.Replace("(100)", "(200)")[..^2] + " /Ff 1>>"), (Looks, Look("200"))]), "a locked field was changed", "locks");
    }

    [Fact]
    public static void ProofsAndTimeStampsPassAlsoWhereNothingMayChange()
    {
        var clock = new TestTimeStampServer { Certificate = Issued("Clock", use: TestTimeStampServer.ForTimeStamps) };
        byte[] certified = Certified(1);
        byte[] proofs = Saved(certified, [(Catalog, Contract()[0][..^2] + " /Perms <</DocMDP 30 0 R>> /DSS <</Certs [50 0 R]>>>>"), (50, RawPdf.Stream("", [1, 2, 3]))]);
        Good(proofs, "proofs");
        byte[] file = Stamped(ByHand(Unsigned(), new Wanted(Anna), [(AnnaField, FieldOfAnna())]), clock);
        Good(file, "a time stamp for the file", clock: Root);
        var stamp = Check(file, clock: Root).Signatures[1];
        True(stamp.IsTimestamp && stamp.ProvenTime is not null, "the time is proven");
        True(Check(file).Signatures[1] is { ProvenTime: null, Trusted: PdfFinding.Unknown }, "a clock that the program does not name proves nothing");
        Assert.Contains("Nobody signed", string.Join(' ', Check(Stamped(Unsigned(), clock), clock: Root).Problems));
        Bad(Stamped(ByHand(Unsigned(), new Wanted(Anna), [(AnnaField, FieldOfAnna())]), clock, "20 250 200 280", " /AP <</N 12 0 R>>"), "a time stamp with a picture over the text", "time stamp that shows");
    }

    [Fact]
    public static void ASecondSignatureOfAStrangerIsNotPassedOver()
    {
        // Anna's signature fits and permits another one. The box of the other covers the text.
        byte[] file = new PdfSigner(Stranger) { Box = new PdfSignatureBox(0, new PdfRect(10, 10, 280, 60)) }.Sign(ByAnna());
        var report = Bad(file, "somebody else signed too", "does not lead to a root");
        Equal("Yes No", string.Join(' ', report.Signatures.Select(one => one.Trusted)));
    }

    // ---- certificates and time ----

    /// <summary>The addresses in a certificate are chosen by whoever made it. Asked for, they would lead a server to any place in its own network.</summary>
    [Fact]
    public static void NothingGoesOnline()
    {
        using var place = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        place.Start();
        string address = $"http://127.0.0.1:{((System.Net.IPEndPoint)place.LocalEndpoint).Port}/a";
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Carla", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509AuthorityInformationAccessExtension([address], [address]));
        request.CertificateExtensions.Add(CertificateRevocationListBuilder.BuildCrlDistributionPointExtension([address]));
        // By an issuer that is not in the file, so that there is something to fetch.
        using var missing = Issued("Missing", usage: X509KeyUsageFlags.KeyCertSign);
        using var carla = request.Create(missing.SubjectName, X509SignatureGenerator.CreateForECDsa(missing.GetECDsaPrivateKey()!), DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(9), [5]).CopyWithPrivateKey(key);
        Equal(PdfFinding.No, Bad(By(carla), "the issuer is not in the file", "does not lead to a root").Signatures[0].Trusted);
        // And by the root, where only the list of withdrawn certificates could be asked for.
        using var known = request.Create(Root.SubjectName, X509SignatureGenerator.CreateForECDsa(Root.GetECDsaPrivateKey()!), DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(9), [6]).CopyWithPrivateKey(key);
        Good(By(known), "issued by the root");
        // Nobody answers here. Whoever asked is still in the queue.
        True(!place.Pending(), "nothing was asked for");
    }

    private static byte[] By(X509Certificate2 certificate, Func<Wanted, Wanted>? more = null) => ByHand(Unsigned(), more?.Invoke(new Wanted(certificate)) ?? new Wanted(certificate), [(AnnaField, FieldOfAnna())]);

    [Fact]
    public static void TheCertificateIsJudged()
    {
        Good(By(Anna), "Anna");
        Equal(PdfFinding.No, Bad(By(Stranger), "somebody else with her name", "does not lead to a root").Signatures[0].Trusted);
        Equal(PdfFinding.Unknown, Bad(By(Issued("Old", fromDay: -900, toDay: -20)), "run out", "nothing proves").Signatures[0].Trusted);
        Equal(PdfFinding.No, Bad(By(Issued("Web", use: "1.3.6.1.5.5.7.3.1")), "for a web server", "something else than signing").Signatures[0].Trusted);
        Equal(PdfFinding.No, Bad(By(Issued("Lock", usage: X509KeyUsageFlags.KeyEncipherment)), "for encryption", "something else than signing").Signatures[0].Trusted);
        // Anna is no issuer: what she signs as one is worth nothing.
        Equal(PdfFinding.No, Bad(By(Issued("Friend of Anna", by: Anna), wanted => wanted with { Signer = signer => { signer.SignedAttributes.Add(Names(signer.Certificate!)); signer.Certificates.Add(Anna); } }), "issued by one who may not").Signatures[0].Trusted);
        Equal(PdfFinding.No, Bad(By(Issued("Short", "RSA 1024")), "a short key", "1024 bits").Signatures[0].StrongAlgorithms);
        Equal(PdfFinding.Yes, Check(By(Issued("Long", "RSA 3072"))).Signatures[0].StrongAlgorithms, "RSA with 3,072 bits");
    }

    [Fact]
    public static void ATimeStampProvesThatTheCertificateWasStillGood()
    {
        var old = Issued("Old", fromDay: -900, toDay: -20);
        byte[] With(TestTimeStampServer server, bool ofSomethingElse = false) => By(old, wanted => wanted with
        {
            Value = content =>
            {
                var message = new SignedCms();
                message.Decode(Message(content, wanted));
                var signer = message.SignerInfos[0];
                signer.AddUnsignedAttribute(new AsnEncodedData(new Oid("1.2.840.113549.1.9.16.2.14"), Stamp(ofSomethingElse ? [1] : signer.GetSignature(), server)));
                return message.Encode();
            },
        });
        var clock = Issued("Clock", use: TestTimeStampServer.ForTimeStamps, fromDay: -900);
        var then = DateTimeOffset.UtcNow.AddDays(-100);
        byte[] file = With(new TestTimeStampServer { Certificate = clock, Time = then });
        Good(file, "signed while it was good", clock: Root);
        True((Check(file, clock: Root).Signatures[0].ProvenTime!.Value - then).Duration() < TimeSpan.FromSeconds(1), "the time of the time stamp");
        True(Check(file).Signatures[0] is { ProvenTime: null, Trusted: PdfFinding.Unknown }, "a clock that the program does not trust");
        Equal(PdfFinding.No, Check(With(new TestTimeStampServer { Certificate = clock, Time = DateTimeOffset.UtcNow }), clock: Root).Signatures[0].Trusted, "stamped too late:");
        Assert.Contains("proves nothing", string.Join(' ', Check(With(new TestTimeStampServer { Certificate = clock, Time = then }, ofSomethingElse: true), clock: Root).Problems));
        Assert.NotEmpty(Check(With(new TestTimeStampServer { Certificate = Issued("Web", fromDay: -900, use: "1.3.6.1.5.5.7.3.1"), Time = then }), clock: Root).Problems);
    }

    [Fact]
    public static void ATimeStampByACertificateThatIsForOtherUsesTooIsRefused()
    {
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var both = new CertificateRequest("CN=Clock", key, HashAlgorithmName.SHA256);
        both.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(TestTimeStampServer.ForTimeStamps), new Oid("1.3.6.1.5.5.7.3.1")], true));
        var clock = both.Create(Root.SubjectName, X509SignatureGenerator.CreateForECDsa(Root.GetECDsaPrivateKey()!), DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(9), [9]).CopyWithPrivateKey(key);
        byte[] file = Stamped(By(Anna), new TestTimeStampServer { Certificate = clock });
        Assert.Contains("other uses", string.Join(' ', Check(file, clock: Root).Problems));
    }

    // ---- formats ----

    [Fact]
    public static void TheFormatsAreReadOrRefused()
    {
        Good(By(Anna, wanted => wanted with { Format = "adbe.pkcs7.detached", Signer = _ => { } }), "the older usual format");
        Assert.Contains("which certificate", Assert.Single(Bad(By(Anna, wanted => wanted with { Signer = _ => { } }), "CAdES without the certificate named").Problems));
        var older = Bad(By(Anna, wanted => wanted with { Format = "adbe.pkcs7.sha1", Value = content => Message(SHA1.HashData(content), wanted, detached: false) }), "the hash in the message", "SHA-1");
        True(older.Signatures[0] is { FitsTheBytes: PdfFinding.Yes, StrongAlgorithms: PdfFinding.No }, "it fits and is weak");
        Equal(PdfFinding.No, Bad(By(Anna, wanted => wanted with { Format = "adbe.pkcs7.sha1", Value = _ => Message(SHA1.HashData([1]), wanted, detached: false) }), "the hash of something else", "changed afterwards").Signatures[0].FitsTheBytes);
        foreach (string format in new[] { "adbe.x509.rsa_sha1", "Something.Else" })
            Equal(PdfFinding.Unknown, Bad(By(Anna, wanted => wanted with { Format = format }), format, "does not read").Signatures[0].FitsTheBytes);
        True(Bad(By(Issued("R", "RSA 2048"), wanted => wanted with { Hash = "1.3.14.3.2.26" }), "SHA-1", "SHA-1").Signatures[0].StrongAlgorithms == PdfFinding.No, "SHA-1 is weak");
    }

    [Fact]
    public static void AMessageThatIsNotForTheFileIsRefused()
    {
        // A mail that Anna signed, with what it says inside. Taken as it is, it would fit every file.
        foreach (string format in new[] { "adbe.pkcs7.detached", "ETSI.CAdES.detached" })
            Equal(PdfFinding.No, Bad(By(Anna, wanted => wanted with { Format = format, Value = _ => Message("Hello Ben"u8.ToArray(), wanted, detached: false) }), "a mail", "content of its own").Signatures[0].FitsTheBytes);
        // The content of the message is the file, and it is in it.
        Bad(By(Anna, wanted => wanted with { Value = content => Message(content, wanted, detached: false)[..^100] }), "cut", "damaged");
        Bad(By(Anna, wanted => wanted with { Value = content => Message([.. content, 1], wanted) }), "other bytes", "changed afterwards");
        // Said to be for something else than a file: a time stamp or another message whose bytes happen to be these.
        Bad(By(Anna, wanted => wanted with { Value = content => { var other = new SignedCms(new ContentInfo(new Oid("1.2.840.113549.1.9.16.1.4"), content), true); var signer = new CmsSigner(Anna); signer.SignedAttributes.Add(Names(Anna)); other.ComputeSignature(signer); return other.Encode(); } }), "another kind", "another kind");
        Bad(By(Anna, wanted => wanted with { Value = _ => [] }), "zeros", "damaged");
        Bad(By(Anna, wanted => wanted with { Value = _ => [0] }), "a zero", "damaged");
        Bad(By(Anna, wanted => wanted with { Value = content => [.. Message(content, wanted), 1] }), "something after it", "no part of the signature");
        Bad(By(Anna, wanted => wanted with { Signer = signer => signer.SignedAttributes.Add(Names(Ben)) }), "another certificate named", "another certificate");
        Bad(By(Anna, wanted => wanted with { Value = content => { var both = new SignedCms(new ContentInfo(content), true); both.ComputeSignature(new CmsSigner(Anna)); both.ComputeSignature(new CmsSigner(Ben)); return both.Encode(); } }), "two signers", "2 signers");
        Bad(By(Anna, wanted => wanted with { Value = content => { var none = new SignedCms(); none.Decode(Message(content, wanted)); none.RemoveSignature(0); return none.Encode(); } }), "no signer", "0 signers");
        Bad(By(Anna, wanted => wanted with { Signer = signer => { signer.IncludeOption = X509IncludeOption.None; signer.SignedAttributes.Add(Names(Anna)); } }), "no certificate", "not in the file");
    }

    // ---- attacks: which bytes ----

    [Fact]
    public static void ByteRangesThatLeaveSomethingOutAreRefused()
    {
        byte[] file = By(Anna);
        var given = new PdfReader(file).Trailer.GetDict("Root")!.GetDict("AcroForm")!.GetArray("Fields")![2] is NuxPdf.Objects.PdfDictionary field ? field.GetDict("V")!.GetArray("ByteRange")! : null!;
        long b = (long)given.Number(1), c = (long)given.Number(2), d = (long)given.Number(3);
        foreach (string range in new[]
        {
            "", "null", "[]", "[0]", "[0 10 20]", $"[0 {b} {c}]", $"[0 -{b} {c} {d}]", $"[0 {b} {c} -{d}]", $"[1 {b - 1} {c} {d}]", $"[0 0 {c} {d}]", $"[0 {b} {b} {d}]", $"[0 {b - 1} {c} {d}]", $"[0 {b + 1} {c} {d}]",
            $"[0 {b} {c + 1} {d - 1}]", $"[0 {b} {c - 1} {d + 1}]", $"[0 {b} {c} {d - 1}]", $"[0 {b} {c} {d - 9}]", $"[0 {b} {c} {d + 1}]", $"[0 {b} {c} 0]", $"[0 {b} {c} {d} 0 0]", $"[0 {b}.0 {c} {d}]", $"[0 {b} {c} 4294967296]", $"[0 {b} 9223372036854775807 {d}]", $"[0 {c} {b} {d}]",
        })
        {
            byte[] made = By(Anna, wanted => wanted with { Range = _ => range });
            // Also with a message that fits just the bytes that the range names, as far as it names any.
            True(Bad(made, range).Signatures.All(one => one.FitsTheBytes == PdfFinding.No), $"\"{range}\"");
        }
    }

    [Fact]
    public static void ASignatureOverPartsOfTheFileIsRefusedAlsoWhereItFitsThem()
    {
        // Signed over a range with a gap that holds more than the signature: whoever made it can change what is in the gap.
        byte[] room = Unsigned(), file = ByHand(room, new Wanted(Anna), [(AnnaField, FieldOfAnna())]);
        string text = Encoding.Latin1.GetString(file);
        int start = text.IndexOf("/ByteRange [", StringComparison.Ordinal), gap = text.IndexOf("/Contents <", start, StringComparison.Ordinal) + 10, after = text.IndexOf('>', gap) + 1;
        foreach (var (from, to, end) in new[] { (gap - 5, after, file.Length), (gap, after + 3, file.Length), (gap, after, file.Length - 20), (gap, after, file.Length - 3), (200, after, file.Length) })
        {
            byte[] made = (byte[])file.Clone();
            Encoding.Latin1.GetBytes($"[0 {from} {to} {end - to}]".PadRight(50)).CopyTo(made, start + 11);
            byte[] value = Message([.. made.AsSpan(0, from), .. made.AsSpan(to, end - to)], new Wanted(Anna));
            Encoding.Latin1.GetBytes(Convert.ToHexString(value).PadRight(after - gap - 2, '0')).CopyTo(made, gap + 1);
            Bad(made, $"a gap from {from - gap} to {to - after}, end {end - file.Length}");
        }
    }

    [Fact]
    public static void SignatureWrappingIsRefused()
    {
        // The second part is moved to the end, and a table of the attacker's stands where the signed one was.
        byte[] file = By(Anna);
        string text = Encoding.Latin1.GetString(file);
        int start = text.IndexOf("/ByteRange [", StringComparison.Ordinal), gap = text.IndexOf("/Contents <", start, StringComparison.Ordinal) + 10, after = text.IndexOf('>', gap) + 1;
        string evil = $">>\nendobj\n4 0 obj\n{Text("Anna pays Ben 900 euros")}\nendobj\n";
        byte[] moved = [.. file.AsSpan(0, after), .. Encoding.Latin1.GetBytes(evil), .. file.AsSpan(after)];
        int now = after + evil.Length;
        Encoding.Latin1.GetBytes($"[0 {gap} {now} {file.Length - after}]".PadRight(50)).CopyTo(moved, start + 11);
        Bad(moved, "the second part was moved");
        // The two parts whole at the end, behind a first part of no bytes or of five.
        foreach (int first in new[] { 0, 5 })
        {
            byte[] both = [.. Saved(file, [(Content, Text("Anna pays Ben 900 euros"))]), .. file.AsSpan(first, gap - first), .. file.AsSpan(after)];
            Encoding.Latin1.GetBytes($"[0 {first} {both.Length - (file.Length - (after - gap) - first)} {file.Length - (after - gap) - first}]".PadRight(50)).CopyTo(both, start + 11);
            Bad(both, $"both parts were moved, the first has {first} bytes");
        }
    }

    [Fact]
    public static void ACopyOfASignatureIsNone()
    {
        byte[] file = By(Anna);
        string text = Encoding.Latin1.GetString(file)[PlaceOf(file, 30)..];
        string copy = text[(text.IndexOf("obj") + 3)..text.IndexOf("endobj")];
        // In the same field, in another one, and as a new one that a page shows.
        Bad(Saved(file, [(30, copy), (Content, Text("Anna pays Ben 900 euros"))]), "the signature written once more", "another object");
        Bad(Saved(file, [(AnnaField, FieldOfAnna(45)), (45, copy)]), "in the same field", "another object");
        Bad(Saved(file, [(BenField, BenBody[..^2] + " /V 45 0 R>>"), (45, copy)]), "in the field of Ben", "another object");
        Bad(Saved(file, [(BenField, BenBody[..^2] + " /V 30 0 R>>")]), "one signature in two fields");
    }

    [Fact]
    public static void ANewSignatureStandsInOneFieldOfItsOwn()
    {
        byte[] file = ByAnna();
        string more = CatalogOf(file).Replace("9 0 R]", "9 0 R 40 0 R]"), page = PageBody.Replace("10 0 R]", "10 0 R 40 0 R]");
        string New(string name) => $"<</Type /Annot /Subtype /Widget /FT /Sig /T ({name}) /Rect [20 100 140 140] /P 3 0 R /V 31 0 R>>";
        byte[] With(string name, params (int, string)[] others) => ByHand(file, new Wanted(Ben), [(Catalog, more), (Page, page), (40, New(name)), .. others], number: 31);
        Good(With("third"), "a new field");
        Bad(With("ben"), "the name of another field", "name of another one");
        // Ben signed once, and the page shows it at two places, as if two had signed.
        Bad(With("third", (BenField, BenBody[..^2] + " /V 31 0 R>>")), "one signature in two fields", "without a signature in it");
        byte[] locked = Locking("/Action /Exclude /Fields [(ben)]");
        string its = Contract()[0].Replace("9 0 R]", "9 0 R 40 0 R]");
        Bad(ByHand(locked, new Wanted(Ben), [(Catalog, its), (Page, page), (40, New("third"))], number: 31), "a new field where all but one are locked", "locks");
        Bad(Saved(file, [(61, CatalogOf(file))], trailer: "/Root 61 0 R /Info 13 0 R", size: 70), "a copy of the catalog", "another catalog");
    }

    // ---- attacks: what was added ----

    private const string Changed = "changed after it was signed", Strange = "cannot be judged";

    [Fact]
    public static void ChangesOfTheDocumentAreFound()
    {
        byte[] file = ByAnna();
        string catalog = CatalogOf(file), anna = Encoding.Latin1.GetString(file)[PlaceOf(file, AnnaField)..];
        anna = anna[(anna.IndexOf("obj") + 3)..anna.IndexOf("endobj")].Trim();
        void Is(string what, string reason, params (int, string)[] objects)
        {
            var report = Bad(Saved(file, objects), what, reason);
            True(report.Signatures.Where(one => one.FieldName == "anna").All(one => one.FitsTheBytes == PdfFinding.Yes), what + ": the signature itself fits, which is why the rest has to be said");
        }
        // Incremental saving.
        Is("the text of a page", Changed, (Content, Text("Anna pays Ben 900 euros")));
        Is("the content of a page is another object", Changed, (Page, PageBody.Replace("/Contents 4", "/Contents 11")));
        Is("the pages", Changed, (Pages, "<</Type /Pages /Kids [14 0 R 3 0 R] /Count 2>>"));
        Is("a page more", Changed, (Pages, "<</Type /Pages /Kids [3 0 R 14 0 R 40 0 R] /Count 3>>"), (40, "<</Type /Page /Parent 2 0 R /MediaBox [0 0 9 9]>>"));
        Is("a page less", Changed, (Pages, "<</Type /Pages /Kids [3 0 R] /Count 1>>"));
        Is("the size of a page", Changed, (Second, "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 100]>>"));
        Is("a script", Changed, (Catalog, catalog[..^2] + " /OpenAction <</S /JavaScript /JS (1)>>>>"));
        Is("layers", Changed, (Catalog, catalog[..^2] + " /OCProperties <</OCGs []>>>>"));
        Is("fields to be drawn anew", Changed, (Catalog, catalog.Replace("/SigFlags 3", "/SigFlags 3 /NeedAppearances true")));
        Is("an XFA form", Changed, (Catalog, catalog.Replace("/SigFlags 3", "/SigFlags 3 /XFA (x)")));
        // Shadow attacks. Hide: what lay over the text becomes something that does not show.
        Is("an object of another kind", Changed, (Content, RawPdf.Stream("/Type /Metadata /Subtype /XML", [])));
        Is("the look of a field without its value", Changed, (Looks, Look("900")));
        Is("a font", Changed, (Font, "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding <</Differences [49 /nine]>>>>"));
        Is("the order on a page", Changed, (Page, PageBody.Replace("6 0 R 7 0 R", "7 0 R 6 0 R")));
        Is("a field is gone", Changed, (Catalog, catalog.Replace("[6 0 R ", "[")));
        Is("a field is gone from the page", Changed, (Page, PageBody.Replace("[6 0 R ", "[")));
        Is("a field lies elsewhere", Changed, (Amount, AmountBody.Replace("20 200", "20 100")));
        Is("a box to tick looks different", Changed, (Ticked, "<</Type /Annot /Subtype /Widget /FT /Btn /T (agreed) /V /Off /AS /Off /Rect [20 160 40 180] /P 3 0 R /AP <</N <</Yes 12 0 R /Off 15 0 R>>>>>>"));
        // Certification attacks: a thing on the page that is not said to be a comment, or a signature field without a signature.
        string with = PageBody.Replace("10 0 R]", "10 0 R 40 0 R]"), more = catalog.Replace("9 0 R]", "9 0 R 40 0 R]");
        Is("an annotation without a kind", Changed, (Page, with), (40, "<</Type /Annot /Rect [20 250 200 280] /AP <</N 12 0 R>>>>"));
        Is("one that takes content away", Changed, (Page, with), (40, "<</Type /Annot /Subtype /Redact /Rect [20 250 200 280]>>"));
        Is("a comment with a script", Changed, (Page, with), (40, "<</Type /Annot /Subtype /Stamp /Rect [20 250 200 280] /AA <</PO <</S /JavaScript /JS (1)>>>>>>"));
        Is("a link", Changed, (Page, with), (40, "<</Type /Annot /Subtype /Link /Rect [20 250 200 280]>>"));
        foreach (string value in new[] { "", " /V 99 0 R", " /V null", " /V <<>>", " /V (x)", " /V <</Type /Sig>>" })
            Is("a new signature field with" + value, value.Contains("<<") ? "" : Changed, (Catalog, more), (Page, with), (40, $"<</Type /Annot /Subtype /Widget /FT /Sig /T (x) /Rect [20 250 200 280] /P 3 0 R /AP <</N 12 0 R>>{value}>>"));
        Is("an empty signature field that shows something now", Changed, (BenField, BenBody[..^2] + " /AP <</N 12 0 R>>>>"));
        Is("a new text field", Changed, (Catalog, more), (Page, with), (40, "<</Type /Annot /Subtype /Widget /FT /Tx /T (x) /V (900) /Rect [20 250 200 280] /P 3 0 R>>"));
        // The box of the signature itself shows something else.
        Is("the box of the signature", Changed, (AnnaField, anna[..^2] + " /MK <</CA (x)>>>>"));
        Is("the signature is taken out", "", (AnnaField, FieldOfAnna().Replace(" /V 30 0 R", "")));
        // An entry twice: two programs read two files.
        Is("a font with two names", "twice", (Font, "<</Type /Font /Subtype /Type1 /BaseFont /Courier /BaseFont /Helvetica>>"));
        Is("a page with two contents", "twice", (Page, PageBody.Replace("/Contents 4 0 R", "/Contents 11 0 R /Contents 4 0 R")));
    }

    [Fact]
    public static void AnObjectThatWasThereBeforeCannotBeSwitchedOn()
    {
        // Hide and replace: the file that was signed has the other text already, and only the table changes.
        byte[] file = ByAnna();
        int hidden = PlaceOf(file, Hidden);
        Bad(Saved(file, [], $"4 1\n{hidden:D10} 00000 n \n"), "a table that names another object");
        string two = Encoding.Latin1.GetString(Unsigned());
        string evil = $"4 0 obj\n{Text("Anna pays Ben 900 euros")}\nendobj\n";
        int xref = two.LastIndexOf("xref\n0 16", StringComparison.Ordinal);
        two = (two[..xref] + evil + two[xref..]).Replace($"startxref\n{xref}", $"startxref\n{xref + evil.Length}");
        byte[] shadow = new PdfSigner(Anna) { FieldName = "anna" }.Sign(Encoding.Latin1.GetBytes(two));
        Good(shadow, "two objects with one number, as it was signed");
        Bad(Saved(shadow, [], $"4 1\n{xref:D10} 00000 n \n"), "the other of the two objects", Strange);
        Bad(Saved(shadow, [], "4 1\n0000000000 00001 f \n"), "an object that is free now", Changed);
        Bad(Saved(shadow, [], trailer: "/Root 14 0 R"), "another catalog");
    }

    [Fact]
    public static void WhatIsNoWholeSaveIsRefused()
    {
        byte[] file = ByAnna(), saved = Saved(file, Filled);
        Good(saved, "a whole save", All);
        string evil = $"4 0 obj\n{Text("Anna pays Ben 900 euros")}\nendobj\n", tail = Encoding.Latin1.GetString(saved)[file.Length..];
        byte[] With(string more) => [.. file, .. Encoding.Latin1.GetBytes(more)];
        string before = Encoding.Latin1.GetString(file)[(Encoding.Latin1.GetString(file).LastIndexOf("startxref") + 10)..];
        Bad(With(evil), "objects without a table");
        Bad(With(evil + "%startxref\n"), "with the word in a comment");
        Bad(With(evil + "startxref\n" + before), "with the old line once more");
        Bad(With(evil + "trailer\n<</Size 60 /Root 1 0 R>>\n%%EOF\n"), "with a trailer alone");
        Bad(With("startxref\n" + before), "the old line alone");
        Bad(With("%%EOF\n"), "a second end");
        Bad(With("% a comment\n"), "a comment");
        Bad(With("hello"), "a word");
        Bad([.. saved, .. "\n5 0 obj\nnull\nendobj\n"u8], "an object after the end");
        Bad(With(tail.Replace("6 0 obj", "7 0 obj")), "another number than the table has");
        Bad(With(tail.Replace("xref\n6 1", "% x\nxref\n6 1")), "a comment before the table");
        Bad(Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(Saved(file, [.. Filled, (Content, Text("x"))])).Replace("\n4 1\n", "\n44 1\n")), "an object that the table does not have");
        Bad(Saved(file, Filled, trailer: "/Root 1 0 R /Info 13 0 R /XRefStm 20"), "a second table that is not there");
        string empty = RawPdf.Stream("/Type /XRef /Size 60 /W [1 4 2] /Index [0 0]", []);
        byte[] room = Unsigned(), prepared = ByHand(Saved(room, [(55, empty)]), new Wanted(Anna), [(AnnaField, FieldOfAnna())]);
        Good(Saved(prepared, Filled), "a save to a file with a table that is not in use", All);
        Bad(Saved(prepared, Filled, trailer: $"/Root 1 0 R /Info 13 0 R /XRefStm {room.Length + 1}"), "a second table for new programs", "names a second one", All);
        // The table leads past the save before it, so the signature that this one added is gone for a program that goes by the tables.
        byte[] twice2 = Saved(saved, [(Content, Text("x"))]);
        string words = Encoding.Latin1.GetString(twice2), prev = $"/Prev {new PdfReader(saved).LastTableAt}", first = $"/Prev {new PdfReader(file).LastTableAt}";
        Bad(Encoding.Latin1.GetBytes(words[..saved.Length] + words[saved.Length..].Replace(prev, first.PadRight(prev.Length))), "a table that passes over one", "does not lead to the one before", All);
        Bad([.. new byte[3], .. file], "bytes before it");
        Good(With("\n\n  \n"), "white space");
        // An object between two others that the table does not have: a program that looks for objects finds it, and one that goes by the table does not.
        Bad(Saved(file, [(Looks, Look("200") + "\nendobj\n" + evil[..^8]), Filled[0]]), "an object that is in no table", "is in no table", All);
        // The first of two saves leads elsewhere. A program that stops there reads another document.
        string twice = Encoding.Latin1.GetString(Saved(saved, Filled));
        int line = twice.IndexOf("startxref\n", file.Length, StringComparison.Ordinal) + 10;
        Bad(Encoding.Latin1.GetBytes(twice[..line] + "0" + twice[(line + 1)..]), "the line of an earlier save", "last line does not lead");
        Bad(Saved(Saved(file, [], trailer: "/Root 14 0 R"), []), "another catalog in an earlier save", "leads to another catalog");
        // The same with packed objects.
        string added = WithProofs(file);
        Good(SavedPacked(file, [(Catalog, added), (50, "<</Certs []>>")]), "proofs in packed objects");
        Bad(SavedPacked(file, [(Catalog, added), (50, "<</Certs []>>")], (Page, PageBody.Replace("/Contents 4", "/Contents 11"))), "a packed object that the table does not have", "holds more than the table says");
        Bad(SavedPacked(file, [(Page, PageBody.Replace("/Contents 4", "/Contents 11"))]), "a page in a packed object", Changed);

        static string WithProofs(byte[] of) => CatalogOf(of)[..^2] + " /DSS 50 0 R>>";
        // Bytes of another file before the beginning move everything.
        Bad([.. "GIF89a"u8, .. file], "the beginning of a picture");
    }

    /// <summary>
    /// A program that finds a table not quite as it should be looks through the bytes for objects, and shows what it finds there: a page that nobody signed. So the added part
    /// has to be right to the letter, and nothing in it may look like a part of a file.
    /// </summary>
    [Fact]
    public static void WhatAnotherProgramCouldTakeForAPartOfTheFileIsRefused()
    {
        byte[] file = ByAnna();
        string catalog = CatalogOf(file), proofs = catalog[..^2] + " /DSS <</Certs [50 0 R]>>>>", other = $"4 0 obj\n{Text("Anna pays Ben 900 euros")}\nendobj\n";
        static byte[] Put(byte[] whole, int from, string old, string now)
        {
            string text = Encoding.Latin1.GetString(whole);
            int at = text.IndexOf(old, from, StringComparison.Ordinal);
            True(at > 0 && old.Length == now.Length, $"\"{old}\" is there, and \"{now}\" is as long");
            return Encoding.Latin1.GetBytes(text[..at] + now + text[(at + old.Length)..]);
        }
        void Is(byte[] changed, string what, string reason) => Bad(changed, what, reason);
        byte[] Proof(string data) => Saved(file, [(Catalog, proofs), (50, RawPdf.Stream("", Encoding.Latin1.GetBytes(data)))]);
        byte[] Remark(string text) => Saved(file, [(Note, NoteBody.Replace("(A note)", $"({text})"))]);

        // As it was reported: the row of the catalog has another generation than the catalog, and an object that nothing uses holds another page.
        byte[] both = Saved(file, [(Catalog, catalog), (50, RawPdf.Stream("", Encoding.Latin1.GetBytes("endstream endobj " + other)))]);
        string row = $"{file.Length + 1:D10} 0000";
        Is(Put(both, file.Length, row + "0 n", row + "1 n"), "a wrong generation and a hidden page", "with the generation 1");
        Is(both, "a hidden page in an object that nothing uses", "is hidden");
        // Each by itself.
        Good(Saved(file, [(Catalog, catalog)]), "the catalog once more");
        Is(Put(Saved(file, [(Catalog, catalog)]), file.Length, row + "0 n", row + "1 n"), "a wrong generation alone", "with the generation 1");
        Is(Put(Saved(file, [(Catalog, catalog)]), file.Length, "\n1 0 obj", "\n1 1 obj"), "a wrong generation of the object", "");
        // A program that fills in forms leaves a font and a form behind that nothing uses. Neither can be taken for a page.
        Good(Saved(file, [(50, "<</Type /Font /Subtype /Type1 /BaseFont /ZapfDingbats>>"), (51, "<</Fields [6 0 R] /DR <</Font <</ZaDb 50 0 R>>>>>>")]), "a font that nothing uses");
        foreach (string unused in new[] { RawPdf.Stream("", "abc"u8.ToArray()), "<</Type /Catalog /Pages 51 0 R>>", "<</Pages 2 0 R>>", "<</Type /Pages>>", "<</Kids [3 0 R]>>", "<</Type /Page>>", "<</Root 1 0 R>>" })
        {
            const string Unused = "nothing in the document leads to it";
            Is(Saved(file, [(50, unused)]), "nothing uses " + unused, Unused);
            Is(Saved(Saved(file, [(50, unused)]), [(Catalog, catalog)]), "nothing uses it in the save before the last: " + unused, Unused);
            Is(Saved(file, [(50, unused)], trailer: "/Root 1 0 R /Info 13 0 R /More 50 0 R"), "only the trailer names " + unused, Unused);
        }

        // Hidden in what the document does use, and accepts.
        Good(Proof("abc"), "a proof");
        Good(Proof("the object 4, its trailer, the xref table and an obj"), "words that are part of nothing");
        foreach (string hidden in new[] { other, "4 0 obj", "14  0\nobj<<", "x endobj", "x endstream y", "xref\n0 1", "startxref", "trailer\n<<", "trailer<<", "a /XRef b", "a /ObjStm/", "%%EOF" })
        {
            Is(Proof(hidden), "in a proof: " + hidden, "is hidden");
            if (!hidden.Contains("stream", StringComparison.Ordinal)) Is(Remark(hidden), "in the text of a comment: " + hidden, "is hidden");
        }
        Is(Remark("A) % 4 0 " + "\n /X (b"), "a comment inside an object", "is hidden");
        Is(Saved(file, [(Note, NoteBody + "\n% x")]), "a comment behind an object", "");
        Equal(0, Check(Remark("100 % (all) \\) %"), All).Problems.Count, "problems with a percent sign in a text:");
        Is(Remark("A) \0 /X (b"), "a byte 0 between two entries", "is hidden");
        Is(Put(Proof("abc"), file.Length, "/Size 60 ", "/Size 60%"), "a comment in the trailer", "");

        // Tables and objects that not every program reads.
        byte[] good = Saved(file, Filled);
        int xref = Encoding.Latin1.GetString(good).IndexOf("xref\n", file.Length, StringComparison.Ordinal);
        Is(Put(good, xref, " 00000 n \n", " 00000 n\n\n"), "a row with another end", "the table cannot be read");
        Is(Put(good, xref, " 00000 n \n", " 0000  n \n"), "a short generation", "the table cannot be read");
        Is(Put(good, file.Length, "\n6 0 obj\n", "\n+6 0 obj"), "a number with a sign", "no object at byte");
        Is(Put(Saved(file, [(Note, NoteBody)]), file.Length, "\n10 0 obj\n<<", "\n010 0 obj<<"), "a number with a zero before it", "no object at byte");
        Is(Saved(file, Filled, size: 10), "a table that says there are fewer objects", "there are only 10");
        Is(Saved(file, Filled, size: 14), "a table that leaves out those that were there", "fewer objects than before");
        Is(Put(Saved(file, [(Catalog, proofs), (50, RawPdf.Stream("", "abc"u8.ToArray()))]), file.Length, "stream\nabc", "stream\rabc"), "data that not every program begins at the same byte", "does not begin or end where it says");
    }

    /// <summary>Data that is packed or encrypted is as good as random, and has a digit before the letters "obj" now and then. That is no object, and an honest file must not be refused for it.</summary>
    [Fact]
    public static void ADigitBeforeTheLettersObjInDataIsNoObject()
    {
        byte[] file = ByAnna();
        string catalog = CatalogOf(file)[..^2] + " /DSS <</Certs [50 0 R]>>>>";
        byte[] With(string data) => Saved(file, [(Catalog, catalog), (50, RawPdf.Stream("", Encoding.Latin1.GetBytes(data)))]);
        // As three protected files had it.
        foreach (string data in new[] { "\xb1s\xf9\x13.O5obj\x1a\x13\xc4\xef71\xf9", "\xc1\x89\xc3\x0f\x8b]9obj\t\xc4L\xd9\xd4\xdc", "\x02\xb3{1\xec\n\x178obj\xb2\xe9\x00h\x824 ", "7obj7", "7obj<\x81", "7obj", "obj", "2 objects", "obj<<", "x\nobj<<" })
            Good(With(data), data);

        // What a program could take for an object that looks for them by itself, wherever they stand.
        const string Content = "<</Length 3>>stream\n0 g\nendstream\nendobj";
        foreach (string header in new[] { "4 0 obj", "4 0obj", "4\n0\nobj", "4\0" + "0\tobj", "4 00000 obj", "x4 0 obj", "4 % x\n0 obj", "4 0 % x\nobj", "4 % x\r% y\r0 obj", "4 0 % x\n  obj", "4 /X 0 obj", "4(x)0 obj", "\x80 0 obj", "4 \x80 0obj", "4 /X 0obj" })
            foreach (string value in new[] { Content, "\n" + Content, "<</A 1>>", "% x\n[1]", "[1]", "(x)", "/X", "<78>", "< 78>", " 7", "\n-7", " .7", "true", " true", " false", " null" })
                Bad(With("\x80\n" + header + value), header + value, "is hidden");
        // Two numbers, or white space behind one, are told whatever follows: an object that cannot be read takes the place of one that can.
        foreach (string two in new[] { "4 0 obj\x1a", "4 0obj\x80\x80", "4 % x\n0obj\x80", "4\n0 obj", "4 % x\n0 obj\x1a", "4 0 objx", "0 obj\x1a", "4,0 obj" }) Bad(With("\x80\n" + two), two, "is hidden");
        // Four more bytes are white space to some programs. No other byte is one, or packed data would be refused for nothing.
        for (int b = 0; b < 256; b++)
        {
            string white = ((char)b).ToString();
            string[] headers = [$"4{white}0{white}obj", $"4{white}0obj", $"0{white}obj"];
            if (b is 0 or 9 or 10 or 12 or 13 or 32 or 0x0B or 0x80 or 0xA0 or 0xFF)
            {
                foreach (string header in headers)
                    foreach (string rest in new[] { "<</A 1>>", "\x1a" }) Bad(With("x\x1a" + header + rest), $"{b:X2}: {header}{rest}", "is hidden");
                foreach (string value in new[] { "<</A 1>>", "[1]", "7", "true" }) Bad(With("x\x1a" + "0obj" + white + value), $"{b:X2} behind the word: {value}", "is hidden");
                Bad(With("x\x1a" + "0obj<" + white + "78>"), $"{b:X2} in a text", "is hidden");
                foreach (string line in new[] { $"4 % x\n{white}0obj\x1a", $"4 % x\n{white}\n0obj\x1a" }) Bad(With(line), $"{b:X2} behind a comment", "is hidden");
                Good(With($"x\x1a" + $"0obj{white}\x1a"), $"{b:X2} and no value");
                Bad(Saved(file, [(Note, NoteBody.Replace("(A note)", $"(A 4{white}0{white}objx note)"))]), $"{b:X2} in a text outside of data", "is hidden");
            }
            else if (!char.IsAsciiDigit((char)b))
            {
                Good(With("x\x1a" + headers[2] + "\x1a"), $"{b:X2} is no white space before the word");
                if ("([</%".IndexOf((char)b) < 0) Good(With("x\x1a" + "0obj" + white + "[1]"), $"{b:X2} is no white space behind the word");
            }
        }
        Bad(With("x endobj"), "the end of one", "is hidden");
        // At the very beginning of the data, and in the second stream of a save.
        Bad(With("4 0 obj" + Content), "at the beginning", "is hidden");
        Bad(Saved(file, [(Catalog, catalog.Replace("50 0 R", "50 0 R 51 0 R")), (50, RawPdf.Stream("", "5obj\x1a"u8.ToArray())), (51, RawPdf.Stream("", "4 0 obj<<>>"u8.ToArray()))]), "in the second one", "is hidden");
        // Outside of the data of a stream one number is enough, as before.
        Bad(Saved(file, [(Note, NoteBody.Replace("(A note)", "(A 5obj\x1a note)"))]), "in a text", "is hidden");
    }

    [Fact]
    public static void PackedObjectsAreWhatTheTableSays()
    {
        byte[] file = ByAnna();
        string catalog = CatalogOf(file), proofs = catalog[..^2] + " /DSS 50 0 R>>";
        byte[] good = SavedPacked(file, [(Catalog, proofs), (50, "<</Certs []>>")]);
        Good(good, "proofs in packed objects");
        string text = Encoding.Latin1.GetString(good);
        int pack = text.IndexOf("70 0 obj", file.Length, StringComparison.Ordinal), rows = text.IndexOf("stream\n", text.IndexOf("71 0 obj", StringComparison.Ordinal), StringComparison.Ordinal) + 7;
        void Is(string what, string reason, string old, string now)
        {
            int at = text.IndexOf(old, pack, StringComparison.Ordinal);
            True(at > 0 && old.Length == now.Length, what);
            Bad(Encoding.Latin1.GetBytes(text[..at] + now + text[(at + old.Length)..]), what, reason);
        }
        void Row(string what, string reason, int at, params byte[] now)
        {
            byte[] changed = [.. good];
            now.CopyTo(changed, rows + at);
            Bad(changed, what, reason);
        }
        // The list in the packed object gives other numbers than the table: a program that goes by the list shows page 4 anew.
        Is("another number in the list", "", $"\n1 0 50 {proofs.Length + 1} ", $"\n1 0 04 {proofs.Length + 1} ");
        Is("the numbers in another order", "", $"\n1 0 50 ", $"\n50 0 1 ");
        Is("a place in the middle of an object", "", $" 50 {proofs.Length + 1} ", $" 50 {proofs.Length + 3} ");
        Is("something between two objects", "is not made of the objects", ">> <</Certs", ">>7<</Certs");
        Is("a comment in a packed object", "", "<</Certs []>>", "<</Certs[]%>>");
        Is("the kind of the packed object is spelled out", "plainly", "/Type /ObjStm /N 2 ", "/Type/#4fbjStm/N 2 ");
        Bad(SavedPackedWith("/Extends 70 0 R ", file, [(Catalog, proofs), (50, "<</Certs []>>")]), "more objects in another packed one", "is not made of the objects");
        // Rows of seven bytes: the kind, four of the place, and two of the generation, or of the place in the packed object.
        Row("the row says the second object, twice", "", 5, 0, 1);
        Row("the row says a place that is not there", "", 5, 0, 9);
        // Where a later save has these objects again, the first of the two is read by nobody but the check.
        Good(Saved(good, [(Catalog, catalog)], size: 90), "a save after it");
        void Earlier(string what, string reason, string old, string now)
        {
            True(text.IndexOf(old, pack, StringComparison.Ordinal) > 0 && old.Length == now.Length, what);
            Bad(Saved(Encoding.Latin1.GetBytes(text[..pack] + text[pack..].Replace(old, now)), [(Catalog, catalog)], size: 90), what + " in an earlier save", reason);
        }
        Earlier("another number in the list", "where that has another one", $"\n1 0 50 {proofs.Length + 1} ", $"\n1 0 04 {proofs.Length + 1} ");
        Earlier("a place in the middle of an object", "is not made of the objects", $" 50 {proofs.Length + 1} ", $" 50 {proofs.Length + 3} ");
        Earlier("a comment in a packed object", "is hidden", "<</Certs []>>", "<<%\n/Cert[]>>");
        Row("the packed object has another generation", "with the generation 1", 14 + 5, 0, 1);
        Row("the table itself has another generation", "", 21 + 5, 0, 1);
    }

    /// <summary>A save that is made of whole objects and a whole table, and in which one object is not where the table says, or a number is that of two.</summary>
    [Fact]
    public static void EveryObjectOfASaveIsWhereItsTableSays()
    {
        byte[] file = ByAnna();
        string proofs = CatalogOf(file)[..^2] + " /DSS 50 0 R>>", other = PageBody.Replace("/Contents 4 0 R", "/Contents 11 0 R");
        (int, string)[] good = [(Catalog, proofs), (50, "<</Certs []>>")];
        Good(Tabled(file, plain: good), "all plain");
        Good(Tabled(file, packed: good), "all packed");
        Good(Tabled(file, plain: good[..1], packed: good[1..]), "one of each");
        Good(Saved(Tabled(file, plain: good), good), "a later table that says there are fewer objects than the number of the table before it");
        byte[] earlier = Tabled(file, plain: good);
        Bad(SavedPackedWith("", earlier, good, trailer: $"/Root 1 0 R /Info 13 0 R /XRefStm {new PdfReader(earlier).LastTableAt}"), "a table for new programs that names a second one", "names a second one");
        // A number for a page, for what it shows and for an object that is new. As its own table has it, the document is as it was signed.
        foreach (var (number, body, instead) in new[] { (Page, PageBody, other), (Info, "<</Title (Contract)>>", "<</Title (Another)>>"), (50, "<</Certs []>>", "<<>>") })
        {
            (int, string)[] one = [(number, body)], rest = [.. good.Where(which => which.Item1 != number)];
            Bad(Tabled(file, plain: [.. rest, (number, instead)], packed: one, rowsFor: "packed"), number + " packed and plain", "does not lead to object " + number);
            Bad(Tabled(file, plain: [.. rest, .. one], packed: [(number, instead)], rowsFor: "plain"), number + " plain and packed", "more than the table says");
            Bad(Tabled(file, plain: [.. rest, .. one], packed: [(number, instead)]), number + " in two rows", "whole saves");
            foreach (bool first in new[] { true, false })
            {
                Bad(Tabled(file, plain: rest, packed: one, table: number, ownRowFirst: first), $"{number} packed and the table, {first}", "whole saves");
                Bad(Tabled(file, plain: [.. rest, .. one], table: number, ownRowFirst: first), $"{number} plain and the table, {first}", "twice");
            }
            Bad(Tabled(file, plain: rest, table: number, ownRow: false), number + " is the table, and no row says so", "in no table");
            Bad(Tabled(file, plain: [.. rest, .. one], packed: [], rowsFor: "free" + number), number + " is free and is there", "does not lead to object " + number);
        }
        // An object of its own that the table does not lead to.
        Bad(Tabled(file, plain: [(Content, Text("Anna pays Ben 100 euros"))], table: Content), "what the page shows and the table", "twice");
        Bad(Tabled(file, plain: good, table: Content, ownRow: false), "the table has the number of what the page shows", "in no table");
        Bad(Tabled(file, plain: good, ownRow: false), "the table has no row for itself", "in no table");
        Bad(Tabled(file, plain: good, ownPlace: -1), "the row of the table for itself says another place", "which is not where");
        // A program that many use says so of its table. With a number that is new, and that nothing leads to, everybody sees the same.
        Good(Tabled(file, plain: good, ownPlace: null), "the table says that its own number is free");
        Good(Saved(Tabled(file, plain: good, ownPlace: null), good, size: 90), "and another save after it");
        Good(Saved(Tabled(file, plain: good, ownPlace: null), [(Catalog, proofs.Replace("50 0", "71 0")), (71, "<</Certs []>>")], size: 90), "a later save that has the number for something else");
        Bad(Tabled(file, plain: good, ownPlace: null, table: Content), "the same with the number of what the page shows", "does not lead to object 4");
        Bad(Tabled(file, plain: good, ownPlace: null, table: 51, generation: 0), "with another generation", "does not lead to object 51");
        Bad(Tabled(file, plain: [(Catalog, proofs.Replace("50 0", "71 0"))], ownPlace: null), "the document leads to it", "leads to object 71");
        Bad(Saved(Tabled(file, plain: good, ownPlace: null), [(Catalog, proofs.Replace("50 0", "71 0"))], size: 90), "a later save leads to it", "leads to object 71");
        Bad(Tabled(file, plain: good, packed: [(70, "<<>>")]), "a packed object with the number of the one that holds it", "whole saves");
        // In a table for old programs too.
        string text = Encoding.Latin1.GetString(Saved(file, good)), place = $"{PlaceOf(Encoding.Latin1.GetBytes(text), 50):D10} 00000 ";
        Bad(Encoding.Latin1.GetBytes(text.Replace(place + "n", place + "f")), "free in a table for old programs", "does not lead to object 50");
        // With two signatures, whichever of the two fields comes first. The table after the first one says that it is no object, and what follows the second one leads to it.
        foreach (string order in new[] { "8 0 R 9 0 R", "9 0 R 8 0 R" })
        {
            byte[] one = ByAnna(objects => objects[Catalog - 1] = objects[Catalog - 1].Replace("8 0 R 9 0 R", order));
            string store = CatalogOf(one)[..^2] + " /DSS 50 0 R>>";
            byte[] two = new PdfSigner(Ben) { FieldName = "ben" }.Sign(Tabled(one, plain: [(Catalog, store), (50, "<</Certs []>>")], ownPlace: null));
            Good(two, "two signatures, " + order);
            string now = CatalogOf(two);
            True(now.Contains("50 0 R", StringComparison.Ordinal), "the store is still there");
            Good(Saved(two, [(Catalog, now), (50, "<</Certs []>>")], size: 90), "two signatures and a save, " + order);
            Bad(Saved(two, [(Catalog, now.Replace("50 0 R", "71 0 R"))], size: 90), "led to after the second signature, " + order, "Signature \"anna\": What was added after it was signed cannot be judged. The document leads to object 71");
            Bad(Tabled(two, plain: [(50, "<</Certs []>>")], table: Content, ownRow: false), "a table after both, " + order, "Signature \"anna\"");
            byte[] between = new PdfSigner(Ben) { FieldName = "ben" }.Sign(Saved(Saved(one, [(Page, other)]), [(Page, PageBody)]));
            var report = Bad(between, "changed and put back before the second, " + order, "Signature \"anna\"");
            True(report.Problems.All(problem => !problem.StartsWith("Signature \"ben\"", StringComparison.Ordinal)), "not told of Ben");
        }
        // The same in a save that another one follows.
        Bad(Saved(Tabled(file, packed: [(Page, PageBody)], table: Page), good, size: 90), "an earlier save", "whole saves");
    }

    /// <summary>The file still has what it showed after a save, whatever a later one says.</summary>
    [Fact]
    public static void WhatALaterSaveTakesBackIsToldAllTheSame()
    {
        const string Again = "a later save changed it again", For = "for a time, which this signature locks";
        byte[] file = ByAnna();
        string proofs = CatalogOf(file)[..^2] + " /DSS 50 0 R>>", other = PageBody.Replace("/Contents 4 0 R", "/Contents 11 0 R");
        (int, string)[] good = [(Catalog, proofs), (50, "<</Certs []>>")];
        byte[] changed = Saved(file, [(Page, other)]);
        Bad(Saved(changed, [(Page, PageBody)]), "a page, put back", Again);
        Bad(SavedPacked(changed, [(Page, PageBody)]), "put back in packed form", Again);
        Bad(Saved(Saved(Saved(file, good), [(Page, other)]), [(Page, PageBody)]), "between other saves", Again);
        Bad(Saved(Tabled(file, plain: good, table: Content), [(Content, Text("Anna pays Ben 100 euros"))], size: 90), "a table with the number of what the page shows", Again);
        var signed = Bad(new PdfSigner(Ben) { FieldName = "ben" }.Sign(Saved(changed, [(Page, PageBody)])), "and signed by Ben then", Again);
        Equal(1, signed.Problems.Count(problem => problem.Contains(Again, StringComparison.Ordinal)), "for Anna, and not for Ben");
        Equal(PdfFinding.No, signed.Signatures[0].ChangesPermitted, "Anna");
        Equal(PdfFinding.Yes, signed.Signatures[1].ChangesPermitted, "Ben");
        // What can be accepted has its name, and is accepted.
        byte[] filled = Saved(Saved(file, [(Amount, AmountBody.Replace("(100)", "(200)")), (Looks, Look("200"))]), [(Amount, AmountBody), (Looks, Look("100"))]);
        Bad(filled, "a field, and back", "did not accept: Fields", Usual);
        Good(filled, "a field, and back, accepted", All);
        byte[] locked = Locking("/Action /Include /Fields [(amount)]");
        var report = Bad(Saved(Saved(locked, [(Amount, AmountBody.Replace("(100)", "(200)"))]), [(Amount, AmountBody)]), "a field that is locked", For);
        Equal(PdfFinding.No, report.Signatures[0].ChangesPermitted, "a field that is locked");
        Good(Saved(Saved(file, good), [(50, "<</Certs [] /CRLs []>>")]), "proofs, and more of them");
        // A field is filled in after both signatures, and then a proof is added: what the file was in between has the signature of Ben too.
        byte[] both = new PdfSigner(Ben) { FieldName = "ben" }.Sign(file);
        Good(Saved(Saved(both, [(Amount, AmountBody.Replace("(100)", "(200)")), (Looks, Look("200"))], size: 90), [(Catalog, CatalogOf(both)[..^2] + " /DSS 50 0 R>>"), (50, "<</Certs []>>")], size: 90), "filled in after two signatures, and a proof", All);
        // A signature field without a signature, in a certified document, that a later save takes out again.
        byte[] certified = Certified(2);
        string catalog = CatalogOf(certified);
        byte[] field = Saved(certified, [(Catalog, catalog.Replace("9 0 R]", "9 0 R 40 0 R]")), (Page, PageBody.Replace("10 0 R]", "10 0 R 40 0 R]")), (40, BenBody.Replace("(ben)", "(carl)"))]);
        report = Bad(Saved(field, [(Catalog, catalog), (Page, PageBody)]), "a new signature field, taken out again", "holds no signature");
        Equal(PdfFinding.No, report.Signatures[0].ChangesPermitted, "a new signature field, taken out again");
        // One that has a signature, which a later save gives to a field that was there.
        const string NewField = "A new signature field was added";
        byte[] signedAnew = ByHand(certified, new Wanted(Ben), [(Catalog, catalog.Replace("9 0 R]", "9 0 R 40 0 R]")), (Page, PageBody.Replace("10 0 R]", "10 0 R 40 0 R]")), (40, BenBody.Replace("(ben)", "(carl)")[..^2] + " /V 41 0 R>>")], number: 41);
        Bad(signedAnew, "a signature in a new field", NewField);
        report = Bad(Saved(signedAnew, [(Catalog, catalog), (Page, PageBody), (BenField, BenBody[..^2] + " /V 41 0 R>>")]), "a signature that was in a new field", NewField);
        Equal(PdfFinding.Unknown, report.Signatures[0].ChangesPermitted, "a signature that was in a new field");
        // What cannot be judged takes nothing from what was found.
        byte[] twice = Saved(file, [(Catalog, proofs), (50, "<</Certs [] /Certs []>>")]);
        Bad(Saved(twice, good), "an entry twice in between", "has an entry twice");
        report = Bad(Saved(twice, [.. good, (Page, other)]), "an entry twice in between, and another page", "has an entry twice");
        Equal(PdfFinding.No, report.Signatures[0].ChangesPermitted, "an entry twice in between, and another page");
        True(report.Problems.Any(problem => problem.Contains("What a page shows", StringComparison.Ordinal)), string.Join(" | ", report.Problems));
    }

    /// <summary>Programs look for the line that leads to the table near the end of the file. Where they do not find it they put the file together anew.</summary>
    [Fact]
    public static void TheEndOfTheFileIsWhereProgramsLookForIt()
    {
        byte[] file = ByAnna(), saved = Saved(file, Filled);
        foreach (char blank in " \n\r\0")
        {
            Good([.. saved, .. Encoding.Latin1.GetBytes(new string(blank, 900))], "blanks at the end", All);
            Bad([.. saved, .. Encoding.Latin1.GetBytes(new string(blank, 1100))], "many blanks at the end", "too far from the end");
            Bad([.. file, .. Encoding.Latin1.GetBytes(new string(blank, 1100))], "many blanks behind what was signed", "too far from the end");
        }
        string text = Encoding.Latin1.GetString(saved);
        int end = text.LastIndexOf("%%EOF", StringComparison.Ordinal);
        Bad(Encoding.Latin1.GetBytes(text[..end] + new string(' ', 1100) + text[end..]), "many blanks in the last lines", "too far from the end");
    }

    /// <summary>A save with a table for new programs. Objects stand by themselves or in packed object 70, and the table can say something else than the truth.</summary>
    private static byte[] Tabled(byte[] file, (int Number, string Body)[]? plain = null, (int Number, string Body)[]? packed = null, int table = 71, bool ownRow = true, bool ownRowFirst = false, int? ownPlace = 0, int generation = 65535, string rowsFor = "")
    {
        var added = new StringBuilder("\n");
        var rows = new List<(int Number, int Type, int A, int B)>();
        int Write(int number, string body)
        {
            int at = file.Length + added.Length;
            added.Append($"{number} 0 obj\n{body}\nendobj\n");
            return at;
        }
        foreach (var (number, body) in plain ?? [])
        {
            int at = Write(number, body);
            if (rowsFor == "free" + number) rows.Add((number, 0, 0, 0));
            else if (rowsFor != "packed" || packed!.All(one => one.Number != number)) rows.Add((number, 1, at, 0));
        }
        if (packed is { Length: > 0 })
        {
            var (list, bodies) = (new StringBuilder(), new StringBuilder());
            for (int i = 0; i < packed.Length; i++)
            {
                list.Append($"{packed[i].Number} {bodies.Length} ");
                bodies.Append(packed[i].Body).Append(' ');
                if (rowsFor != "plain") rows.Add((packed[i].Number, 2, 70, i));
            }
            rows.Add((70, 1, Write(70, RawPdf.Stream($"/Type /ObjStm /N {packed.Length} /First {list.Length}", Encoding.Latin1.GetBytes(list.ToString() + bodies))), 0));
        }
        int last = file.Length + added.Length;
        if (ownRow) rows.Insert(ownRowFirst ? 0 : rows.Count, ownPlace is { } off ? (table, 1, last + off, 0) : (table, 0, 0, generation));
        byte[] data = [.. rows.SelectMany(row => new[] { (byte)row.Type, (byte)(row.A >> 24), (byte)(row.A >> 16), (byte)(row.A >> 8), (byte)row.A, (byte)(row.B >> 8), (byte)row.B })];
        Write(table, RawPdf.Stream($"/Type /XRef /Size 80 /W [1 4 2] /Index [{string.Join(' ', rows.Select(row => row.Number + " 1"))}] /Root 1 0 R /Info 13 0 R /Prev {new PdfReader(file).LastTableAt}", data));
        return [.. file, .. Encoding.Latin1.GetBytes(added.Append($"startxref\n{last}\n%%EOF\n").ToString())];
    }

    /// <summary>Its type and its format both say that it is a time stamp, or neither does. Otherwise one part of a program takes it for one, and another does not.</summary>
    [Fact]
    public static void HalfATimeStampIsNone()
    {
        var clock = new TestTimeStampServer { Certificate = Issued("Clock", use: TestTimeStampServer.ForTimeStamps) };
        PdfSignatureReport With(byte[] file) => Check(file, All, clock: Root);
        byte[] anna = By(Anna);
        string picture = " /AP <</N 12 0 R>>", perms = Contract()[0][..^2] + " /Perms <</DocMDP 30 0 R>>>>";
        Good(Stamped(anna, clock), "a time stamp", clock: Root);
        Good(Stamped(Certified(1), clock, catalog: perms), "a time stamp where nothing may change", clock: Root);

        // As it was reported: a token of a trusted server in a signature whose box covers the page. It is no signer, and it was called a signature.
        foreach (string type in new[] { "Sig", "", "Other" })
            foreach (var (rect, more) in new[] { ("0 0 300 300", picture), ("0 0 0 0", "") })
            {
                var report = With(Stamped(anna, clock, rect, more, type));
                True(report.Signatures[0].Problems.Count > 0 && report.Signatures[0].Changes.HasFlag(PdfSignatureChanges.Other), $"{type}, {rect}: Anna's signature says it: {string.Join(" | ", report.Problems)}");
                True(report.Signatures[1] is { IsTimestamp: false, ProvenTime: null } && report.Signatures[1].Problems[0].Contains("a signature and a time stamp at once", StringComparison.Ordinal), $"{type}, {rect}: and so does the other");
            }
        // The reverse: Ben signs, and it is said to be a time stamp, which is always permitted, and has no signer.
        foreach (string format in new[] { "ETSI.CAdES.detached", "adbe.pkcs7.detached", "adbe.pkcs7.sha1", "Other" })
            foreach (var (file, its) in new[] { (Certified(1), perms), (anna, null) })
            {
                var report = With(Stamped(file, clock, format: format, catalog: its, stamps: false));
                True(report.Signatures[0].ChangesPermitted == PdfFinding.No && report.Signatures[0].Problems.Count > 0, $"{format}: Anna's signature says it");
                True(report.Signatures[1] is { IsTimestamp: false } && report.Signatures[1].Problems.Count > 0, $"{format}: Ben's is no time stamp");
            }
        // A field that is there already, and empty.
        foreach (var (type, format) in new[] { ("DocTimeStamp", "ETSI.RFC3161"), ("Sig", "ETSI.RFC3161"), ("DocTimeStamp", "ETSI.CAdES.detached") })
            True(With(ByHand(anna, new Wanted(Ben) { Type = type, Format = format, Value = format == "ETSI.RFC3161" ? content => Stamp(content, clock) : null }, [(BenField, BenBody[..^2] + " /V 31 0 R>>")], number: 31)).Signatures[0].Problems.Count > 0, $"{type} {format} in the field of Ben");

        // A time stamp shows nothing.
        foreach (var (rect, more) in new[] { ("0 0 300 300", ""), ("0 0 300 300", picture), ("0 0 0 0", picture), ("0 0 0 1", ""), ("0 0 0", ""), ("0 0 0 0 9", ""), ("0 0 0 /X", ""), ("0 0 0 0", " /AP <</N <</On 12 0 R>>>>"), ("0 0 0 0", " /AP <</D 12 0 R>>") })
            True(With(Stamped(anna, clock, rect, more)).Signatures[0].Problems.Any(one => one.Contains("time stamp that shows", StringComparison.Ordinal)), $"a time stamp with [{rect}]{more}");
        byte[] empty = ByHand(Unsigned(objects => objects[Hidden - 1] = RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 0 0]", [])), new Wanted(Anna), [(AnnaField, FieldOfAnna())]);
        Good(Stamped(empty, clock, more: " /AP <</N 11 0 R>>"), "a drawing of nothing, which some programs add", clock: Root);
    }

    [Fact]
    public static void WhatIsAddedBesideASignatureIsNamed()
    {
        byte[] file = ByAnna();
        string catalog = CatalogOf(file);
        string Without(string entry) => Contract()[0].Replace(entry, "");
        // How fields are drawn that do not say it themselves.
        byte[] plain = new PdfSigner(Anna) { FieldName = "anna" }.Sign(Unsigned(objects => objects[0] = Without(" /DA (/F1 12 Tf 0 g)")));
        byte[] drawn = Saved(plain, [(Catalog, CatalogOf(plain).Replace("/SigFlags", "/DA (/F1 40 Tf 1 g) /SigFlags"))]);
        Equal(PdfSignatureChanges.Fields, Check(drawn).Signatures[0].Changes, "a /DA for the form:");
        Assert.NotEmpty(Check(drawn).Problems);
        Good(drawn, "and it can be accepted, like fields that are filled in", All);
        byte[] fonts = Saved(file, [(Catalog, catalog.Replace("/F1 5 0 R>>", "/F1 5 0 R /F2 5 0 R>>"))]);
        Equal(PdfSignatureChanges.Fields, Check(fonts).Signatures[0].Changes, "a font for the form:");
        Bad(Saved(file, [(Catalog, catalog.Replace("/F1 12 Tf", "/F1 40 Tf"))]), "another /DA", Changed);
        byte[] unmarked = ByHand(Unsigned(objects => objects[0] = Without(" /SigFlags 3")), new Wanted(Anna), [(AnnaField, FieldOfAnna())]);
        Bad(Saved(unmarked, [(Catalog, Contract()[0])]), "the mark that there are signatures, without a new one", Changed);

        // The store of proofs and the list of extensions are accepted unseen, so they hold nothing else.
        Good(Saved(file, [(Catalog, catalog[..^2] + " /DSS <</Type /DSS /Certs [50 0 R] /VRI <</AB <</Type /VRI /Cert [50 0 R] /TU (D:2026)>>>>>>>>"), (50, RawPdf.Stream("", [1]))]), "proofs for each signature");
        foreach (string store in new[] { "<</Certs [50 0 R] /More 50 0 R>>", "<</Certs [<</A 50 0 R>>]>>", "<</Certs 50 0 R>>", "<</VRI <</AB <</More 50 0 R>>>>>>", "<</VRI [50 0 R]>>", "50 0 R" })
            Bad(Saved(file, [(Catalog, catalog[..^2] + $" /DSS {store}>>"), (50, RawPdf.Stream("", [1]))]), "proofs that are none: " + store, Changed);
        Bad(Saved(file, [(Catalog, System.Text.RegularExpressions.Regex.Replace(catalog, "/Extensions ?<<", "/Extensions <</AB 50 0 R ")), (50, RawPdf.Stream("", [1]))]), "an extension that is a stream", Changed);

        // The box of a new signature has what a box has.
        string more = catalog.Replace("9 0 R]", "9 0 R 40 0 R]"), page = PageBody.Replace("10 0 R]", "10 0 R 40 0 R]");
        byte[] Third(string entry) => ByHand(file, new Wanted(Ben), [(Catalog, more), (Page, page), (40, $"<</Type /Annot /Subtype /Widget /FT /Sig /T (third) /Rect [20 100 140 140] /P 3 0 R /V 31 0 R{entry}>>")], number: 31);
        Good(Third(" /F 132 /MK <<>> /AP <</N 12 0 R>>"), "a box");
        foreach (string entry in new[] { " /OC <</Type /OCG /Name (x)>>", " /AA <<>>", " /More 12 0 R" }) Bad(Third(entry), "a box with" + entry, Changed);
    }

    [Fact]
    public static void WhatIsAddedToAProtectedFileIsCompared()
    {
        var (file, trailer) = Protected();
        Good(file, "a protected file");
        var reader = new PdfReader(file);
        string text = Encoding.Latin1.GetString(file);
        string Body(int number) => text[(text.IndexOf("obj", PlaceOf(file, number), StringComparison.Ordinal) + 3)..text.IndexOf("endobj", PlaceOf(file, number), StringComparison.Ordinal)].Trim();
        byte[] Later(string more, params (int, string)[] objects) => Saved(file, objects, trailer: trailer + more, size: 90);
        int page = PdfDocument.Open(file).Pages[0].Dictionary["Contents"] is PdfRef contents ? contents.Number : 0;
        Good(Later("", (page, Body(page))), "the page once more");
        string body = Body(page);
        int at = body.IndexOf("stream", StringComparison.Ordinal) + 8;
        Bad(Later("", (page, body[..at] + (char)(body[at] ^ 1) + body[(at + 1)..])), "another byte of the page", Changed);
        Bad(Later("", (89, "<</Type /Page>>")), "an object that nothing uses", "nothing in the document leads to it");
        Bad(Saved(file, [(page, body)], trailer: "/Root 1 0 R", size: 90), "a save without the protection", "");
        Bad(Saved(Saved(file, [], trailer: trailer.Replace("/Encrypt", "/Other"), size: 90), [], trailer: trailer, size: 90), "an earlier save without the protection", "one save is protected");
        // A packed object is protected as a whole, and the numbers in it are seen only without that.
        const System.Reflection.BindingFlags Own = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        object keeps = typeof(PdfReader).GetField("_decryptor", Own)!.GetValue(reader)!;
        using var aes = Aes.Create();
        aes.Key = (byte[])keeps.GetType().GetField("_key", Own)!.GetValue(keeps)!;
        Equal(32, aes.Key.Length, "a key for every object:");
        byte[] Hidden(byte[] data) => [.. aes.IV, .. aes.EncryptCbc(data, aes.IV)];
        int pages = ((PdfRef)PdfDocument.Open(file).Pages[0].Dictionary["Parent"]!).Number;
        Good(SavedPackedWith("", file, [(pages, Body(pages))], trailer: trailer, hidden: Hidden), "the list of the pages once more, packed");
        Bad(SavedPackedWith("", file, [(pages, Body(pages))], [(page, "<<>>")], trailer, Hidden), "a packed object that the table does not have", "holds more than the table says");
        Bad(SavedPackedWith("", file, [(pages, Body(pages))], trailer: trailer), "a packed object without the protection", "");
        // The signer of this package adds to such a file too.
        Good(new PdfSigner(Ben) { FieldName = "ben", Password = "owner" }.Sign(file), "Ben signs too");
    }

    /// <summary>The signed part can have a table for old programs and one for new ones. What is added is judged there as everywhere.</summary>
    [Fact]
    public static void AFileWithTwoKindsOfTablesIsCompared()
    {
        var (hybrid, plain, second) = Hybrid();
        Assert.Contains("no more", Encoding.Latin1.GetString(((PdfStream)PdfDocument.Open(hybrid).Pages[0].Dictionary.Get("Contents")!).Decode()));
        byte[] file = ByHand(hybrid, new Wanted(Anna), [(AnnaField, FieldOfAnna())]);
        Good(file, "signed");
        Good(Saved(file, Filled), "filled in", All);
        Bad(Saved(file, [(Content, Text("Anna pays Ben 100 euros"))]), "the page", Changed);
        Bad(Saved(file, [], $"4 1\n{PlaceOf(plain, Content):D10} 00000 n \n"), "the page that only old programs show", Strange);
        Bad(Saved(file, [], "4 1\n0000000000 00001 f \n"), "no page", Changed);
        Bad(Saved(file, Filled, trailer: $"/Root 1 0 R /Info 13 0 R /XRefStm {second}"), "the second table named once more", "names a second one");
    }

    [Fact]
    public static void ASignatureThatIsTakenOutIsMissed()
    {
        byte[] both = ByHand(By(Anna), new Wanted(Ben), [(BenField, BenBody[..^2] + " /V 31 0 R>>")], number: 31);
        Good(both, "both");
        Bad(Saved(both, [(BenField, BenBody)]), "Ben's signature is gone", "no longer");
        // Cut off after the first signature it is the file that Anna signed, and nothing can show that there was more.
        Good(both[..Check(both).Signatures[0].SignedLength], "cut back");
    }

    [Fact]
    public static void EveryByteOfASignedFileCounts()
    {
        var clock = new TestTimeStampServer { Certificate = Issued("Clock", use: TestTimeStampServer.ForTimeStamps) };
        byte[] first = By(Anna), file = Stamped(ByHand(first, new Wanted(Ben), [(BenField, BenBody[..^2] + " /V 31 0 R>>")], number: 31), clock);
        Good(file, "as it was made", clock: Root);
        string text = Encoding.Latin1.GetString(file), facts = Facts(Check(file, All, clock: Root));
        int last = text.LastIndexOf("/Contents <", StringComparison.Ordinal);
        var random = new Random(int.Parse(Environment.GetEnvironmentVariable("NUXPDF_BYTE_SEED") ?? "255"));
        // The zeros after a message are many and all the same: a few of them are enough. Everything else is changed, one byte at a time.
        var places = new List<int>();
        for (int i = 0; i < file.Length; i++)
            if (!(text[i] == '0' && i > 20 && i + 20 < text.Length && text.AsSpan(i - 20, 41).TrimStart('0').IsEmpty) || random.Next(400) == 0) places.Add(i);
        int step = Environment.GetEnvironmentVariable("NUXPDF_EVERY_BYTE") == "1" ? 1 : 23, passed = 0, tried = 0;
        var wrong = new List<string>();
        for (int k = random.Next(step); k < places.Count; k += step)
        {
            int at = places[k];
            byte was = file[at], put;
            do put = (byte)random.Next(256); while (put == was);
            // In turn a byte is changed, taken out and put in.
            string how = (k % 3) switch { 0 => "changed", 1 => "taken out", _ => "put in" };
            byte[] changed = how == "changed" ? [.. file.AsSpan(0, at), put, .. file.AsSpan(at + 1)] : how == "taken out" ? [.. file.AsSpan(0, at), .. file.AsSpan(at + 1)] : [.. file.AsSpan(0, at), put, .. file.AsSpan(at)];
            tried++;
            var report = Check(changed, All, clock: Root);
            if (report.Problems.Count > 0) continue;
            // The last signature cannot be for its own value. In that, some bytes say nothing: whether a letter of a hexadecimal number is small, and
            // a list of algorithms that only helps to read the message. Every fact then has to be what it was.
            bool same = at > last && at < file.Length && text.IndexOf('>', at) == text.IndexOf('>', last) && Facts(report) == facts;
            passed++;
            if (!same) wrong.Add($"byte {at}, {was:X2} {how}, {put:X2}, in {text[Math.Max(0, at - 30)..Math.Min(text.Length, at + 10)].ReplaceLineEndings(" ")}");
        }
        TestContext.Current.TestOutputHelper?.WriteLine($"{tried} of {places.Count} places, {passed} passed");
        True(wrong.Count == 0, $"{wrong.Count} of {tried} changes are not noticed: {string.Join("; ", wrong.Take(8))}");

        static string Facts(PdfSignatureReport report) => string.Join('\n', report.Signatures.Select(one =>
            $"{one.FieldName} {one.IsTimestamp} {one.FitsTheBytes} {one.SignedLength} {one.Changes} {one.ChangesPermitted} {one.Certificate!.Thumbprint} {one.Trusted} {one.StrongAlgorithms} {one.StatedTime:O} {one.ProvenTime:O}"));
    }
}
