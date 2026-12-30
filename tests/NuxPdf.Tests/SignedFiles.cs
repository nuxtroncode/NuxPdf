using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using NuxPdf.IO;
using NuxPdf.Signing;

/// <summary>
/// NUXPDF-255. Signed files for the tests of the check, written by hand so that each can be wrong in one way, and signed with certificates that
/// are made up here and that nobody trusts.
/// </summary>
internal static class SignedFiles
{
    public static readonly X509Certificate2 Root = Issuer("Test Root");
    public static readonly X509Certificate2 Anna = Issued("Anna Example"), Ben = Issued("Ben Example");
    /// <summary>One that no root of the tests vouches for.</summary>
    public static readonly X509Certificate2 Stranger = TestCertificates.New("Anna Example");

    private static X509Certificate2 Issuer(string name)
    {
        var request = TestCertificates.Request(name, "P-256");
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddYears(-9), DateTimeOffset.UtcNow.AddYears(9));
    }

    public static X509Certificate2 Issued(string name, string key = "P-256", int fromDay = -1, int toDay = 30, X509Certificate2? by = null, HashAlgorithmName? hash = null, string? use = null, X509KeyUsageFlags usage = X509KeyUsageFlags.DigitalSignature)
    {
        var request = TestCertificates.Request(name, key);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(usage, true));
        if (use is not null) request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(use)], true));
        by ??= Root;
        var own = (AsymmetricAlgorithm?)request.PublicKey.GetRSAPublicKey() ?? request.PublicKey.GetECDsaPublicKey()!;
        X509SignatureGenerator signs = X509SignatureGenerator.CreateForECDsa(by.GetECDsaPrivateKey()!);
        // The request keeps its key to itself, so a new one is put into it.
        if (own is RSA rsa)
        {
            var made = RSA.Create(rsa.KeySize);
            var again = new CertificateRequest(request.SubjectName, made, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            foreach (var one in request.CertificateExtensions) again.CertificateExtensions.Add(one);
            return again.Create(by.SubjectName, signs, DateTimeOffset.UtcNow.AddDays(fromDay), DateTimeOffset.UtcNow.AddDays(toDay), RandomNumberGenerator.GetBytes(8)).CopyWithPrivateKey(made);
        }
        var key2 = ECDsa.Create(((ECDsa)own).ExportParameters(false).Curve);
        var second = new CertificateRequest(request.SubjectName, key2, hash ?? HashAlgorithmName.SHA256);
        foreach (var one in request.CertificateExtensions) second.CertificateExtensions.Add(one);
        return second.Create(by.SubjectName, signs, DateTimeOffset.UtcNow.AddDays(fromDay), DateTimeOffset.UtcNow.AddDays(toDay), RandomNumberGenerator.GetBytes(8)).CopyWithPrivateKey(key2);
    }

    // ---- a contract ----

    public const int Catalog = 1, Pages = 2, Page = 3, Content = 4, Font = 5, Amount = 6, Ticked = 7, AnnaField = 8, BenField = 9, Note = 10, Hidden = 11, Looks = 12, Info = 13, Second = 14;

    public const string PageBody = "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Contents 4 0 R /Resources <</Font <</F1 5 0 R>>>> /Annots [6 0 R 7 0 R 8 0 R 9 0 R 10 0 R]>>";
    public const string AmountBody = "<</Type /Annot /Subtype /Widget /FT /Tx /T (amount) /V (100) /Rect [20 200 120 220] /P 3 0 R /AP <</N 12 0 R>>>>";
    public const string BenBody = "<</Type /Annot /Subtype /Widget /FT /Sig /T (ben) /Rect [160 20 280 60] /P 3 0 R>>";
    public const string NoteBody = "<</Type /Annot /Subtype /Text /Contents (A note) /Rect [250 250 270 270] /P 3 0 R>>";
    public static string Text(string text) => RawPdf.Stream("", Encoding.Latin1.GetBytes($"BT /F1 14 Tf 20 260 Td ({text}) Tj ET"));
    public static string Look(string text) => RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 100 20] /Resources <</Font <</F1 5 0 R>>>>", Encoding.Latin1.GetBytes($"BT /F1 12 Tf 2 5 Td ({text}) Tj ET"));

    /// <summary>A contract with a text field, a box to tick, two signature fields, a note, and an object that nothing uses.</summary>
    public static string[] Contract(Action<string[]>? change = null)
    {
        string[] objects =
        [
            "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [6 0 R 7 0 R 8 0 R 9 0 R] /DR <</Font <</F1 5 0 R>>>> /DA (/F1 12 Tf 0 g) /SigFlags 3>>>>",
            "<</Type /Pages /Kids [3 0 R 14 0 R] /Count 2>>", PageBody, Text("Anna pays Ben 100 euros"), "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>", AmountBody,
            "<</Type /Annot /Subtype /Widget /FT /Btn /T (agreed) /V /Off /AS /Off /Rect [20 160 40 180] /P 3 0 R /AP <</N <</Yes 15 0 R /Off 11 0 R>>>>>>",
            "<</Type /Annot /Subtype /Widget /FT /Sig /T (anna) /Rect [20 20 140 60] /P 3 0 R>>", BenBody, NoteBody,
            Text("Anna pays Ben 900 euros"), Look("100"), "<</Title (Contract)>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300]>>", Look("x"),
        ];
        change?.Invoke(objects);
        return objects;
    }

    public static byte[] Unsigned(Action<string[]>? change = null) => RawPdf.Build("/Root 1 0 R /Info 13 0 R", Contract(change));

    /// <summary>The contract, signed by Anna in her field with NuxPdf.Signing.</summary>
    public static byte[] ByAnna(Action<string[]>? change = null) => new PdfSigner(Anna) { FieldName = "anna" }.Sign(Unsigned(change));

    // ---- a save after another ----

    /// <summary>Adds a save with a table to a file, as the format has it. Each object is the text between "obj" and "endobj".</summary>
    /// <param name="file">The file.</param>
    /// <param name="objects">The objects, new or in place of others.</param>
    /// <param name="alsoInTheTable">Entries of the table for objects that the save does not have, as "4 1\n0000000815 00000 n \n".</param>
    /// <param name="trailer">More entries of the trailer.</param>
    public static byte[] Saved(byte[] file, (int Number, string Body)[] objects, string alsoInTheTable = "", string trailer = "/Root 1 0 R /Info 13 0 R", bool withTable = true, int size = 60)
    {
        var added = new StringBuilder("\n");
        var table = new StringBuilder("xref\n");
        foreach (var (number, body) in objects)
        {
            table.Append($"{number} 1\n{file.Length + added.Length:D10} 00000 n \n");
            added.Append($"{number} 0 obj\n{body}\nendobj\n");
        }
        table.Append(alsoInTheTable);
        int at = file.Length + added.Length;
        if (withTable) added.Append(table).Append($"trailer\n<</Size {size} {trailer} /Prev {new PdfReader(file).LastTableAt}>>\nstartxref\n{at}\n%%EOF\n");
        return [.. file, .. Encoding.Latin1.GetBytes(added.ToString())];
    }

    /// <summary>Adds a save whose objects are packed, with a cross-reference stream as its table.</summary>
    /// <param name="file">The file.</param>
    /// <param name="objects">The objects.</param>
    /// <param name="unlisted">Objects that are packed with them and that the table does not name.</param>
    public static byte[] SavedPacked(byte[] file, (int Number, string Body)[] objects, params (int Number, string Body)[] unlisted) => SavedPackedWith("", file, objects, unlisted);

    /// <summary>The same, with more entries of the packed object.</summary>
    public static byte[] SavedPackedWith(string entries, byte[] file, (int Number, string Body)[] objects, (int Number, string Body)[]? unlisted = null, string trailer = "/Root 1 0 R /Info 13 0 R", Func<byte[], byte[]>? hidden = null)
    {
        unlisted ??= [];
        var (list, bodies) = (new StringBuilder(), new StringBuilder());
        foreach (var (number, body) in objects.Concat(unlisted))
        {
            list.Append($"{number} {bodies.Length} ");
            bodies.Append(body).Append(' ');
        }
        string pack = $"\n70 0 obj\n{RawPdf.Stream($"{entries}/Type /ObjStm /N {objects.Length + unlisted.Length} /First {list.Length}", (hidden ?? (data => data))(Encoding.Latin1.GetBytes(list.ToString() + bodies)))}\nendobj\n";
        int at = file.Length + pack.Length;
        var rows = new List<byte>();
        void Row(int type, int a, int b) => rows.AddRange([(byte)type, (byte)(a >> 24), (byte)(a >> 16), (byte)(a >> 8), (byte)a, (byte)(b >> 8), (byte)b]);
        for (int i = 0; i < objects.Length; i++) Row(2, 70, i);
        Row(1, file.Length + 1, 0);
        Row(1, at, 0);
        string index = string.Join(' ', objects.Select(one => one.Number + " 1")) + " 70 2";
        string table = $"71 0 obj\n{RawPdf.Stream($"/Type /XRef /Size 80 /W [1 4 2] /Index [{index}] {trailer} /Prev {new PdfReader(file).LastTableAt}", [.. rows])}\nendobj\nstartxref\n{at}\n%%EOF\n";
        return [.. file, .. Encoding.Latin1.GetBytes(pack + table)];
    }

    /// <summary>A file with a table for old programs and a second one for new ones, which alone knows the page that is shown; the file it was made of; and where the second table is.</summary>
    public static (byte[] File, byte[] Plain, int Second) Hybrid()
    {
        byte[] plain = Unsigned(), hidden = Saved(plain, [(Content, Text("Anna pays Ben 100 euros, and no more"))]);
        int place = PlaceOf(hidden, Content);
        string rows = Encoding.Latin1.GetString([1, (byte)(place >> 24), (byte)(place >> 16), (byte)(place >> 8), (byte)place, 0, 0]);
        string body = Encoding.Latin1.GetString(hidden)[plain.Length..Encoding.Latin1.GetString(hidden).LastIndexOf("xref\n4 1", StringComparison.Ordinal)];
        string stream = $"55 0 obj\n{RawPdf.Stream("/Type /XRef /Size 60 /W [1 4 2] /Index [4 1]", Encoding.Latin1.GetBytes(rows))}\nendobj\n";
        int second = plain.Length + body.Length, table = second + stream.Length;
        byte[] file = [.. plain, .. Encoding.Latin1.GetBytes($"{body}{stream}xref\n4 1\n0000000000 00000 f \ntrailer\n<</Size 60 /Root 1 0 R /Info 13 0 R /Prev {new PdfReader(plain).LastTableAt} /XRefStm {second}>>\nstartxref\n{table}\n%%EOF\n")];
        return (file, plain, second);
    }

    /// <summary>A file that everybody can open and that is protected all the same, signed by Anna, and what the trailer of a later save has to say.</summary>
    public static (byte[] File, string Trailer) Protected()
    {
        var doc = NuxPdf.PdfDocument.Open(Unsigned());
        doc.CompressObjects = false;
        doc.Security.Encrypt("", "owner");
        byte[] file = new PdfSigner(Anna) { FieldName = "anna", Password = "owner" }.Sign(doc.ToArray());
        string all = Encoding.Latin1.GetString(file);
        // Strings of the table are not protected, and are taken as they stand.
        var its = new PdfReader(file).Trailer;
        string Said(string name)
        {
            int at = all.LastIndexOf("/" + name + " ", StringComparison.Ordinal);
            var p = new PdfParser(file, null, at + name.Length + 1);
            p.ParseObject();
            return all[at..p.Pos];
        }
        return (file, string.Join(' ', new[] { "Root", "Info", "Encrypt", "ID" }.Where(its.ContainsKey).Select(Said)));
    }

    public static int PlaceOf(byte[] file, int number) => (int)new PdfReader(file).Places.Single(place => place.Number == number).At;

    /// <summary>The catalog as the last save has it: NuxPdf.Signing names an extension in it.</summary>
    public static string CatalogOf(byte[] file)
    {
        string text = Encoding.Latin1.GetString(file)[PlaceOf(file, Catalog)..];
        return text[(text.IndexOf("obj") + 3)..text.IndexOf("endobj")].Trim();
    }

    // ---- signatures written by hand ----

    public sealed record Wanted(X509Certificate2 By)
    {
        public string Format { get; init; } = "ETSI.CAdES.detached";
        public string Type { get; init; } = "Sig";
        /// <summary>More entries of the signature, such as /Reference.</summary>
        public string More { get; init; } = "";
        /// <summary>Makes the value for the bytes, in place of a message as it should be.</summary>
        public Func<byte[], byte[]>? Value { get; init; }
        public Func<string, string> Range { get; init; } = range => range;
        public string Hash { get; init; } = "2.16.840.1.101.3.4.2.1";
        /// <summary>Changes the signer before it signs.</summary>
        public Action<CmsSigner>? Signer { get; init; }
    }

    /// <summary>Signs with a save of its own: the signature is object 30, and the objects that are given name it.</summary>
    public static byte[] ByHand(byte[] file, Wanted wanted, (int Number, string Body)[] objects, int number = 30, int room = 12000)
    {
        string empty = new('0', room), range = new(' ', 50);
        byte[] made = Saved(file, [.. objects, (number, $"<<{(wanted.Type.Length > 0 ? "/Type /" + wanted.Type : "")} /Filter /Adobe.PPKLite /SubFilter /{wanted.Format} /ByteRange {range} /Contents <{empty}> /M (D:20260102030405Z){wanted.More}>>")]);
        string text = Encoding.Latin1.GetString(made);
        int gap = text.LastIndexOf("<" + empty, StringComparison.Ordinal), after = gap + room + 2;
        Encoding.Latin1.GetBytes(wanted.Range($"[0 {gap} {after} {made.Length - after}]")).CopyTo(made, text.LastIndexOf(range + " /Contents", StringComparison.Ordinal));
        byte[] content = [.. made.AsSpan(0, gap), .. made.AsSpan(after)];
        byte[] value = wanted.Value is { } make ? make(content) : Message(content, wanted);
        Encoding.Latin1.GetBytes(Convert.ToHexString(value)).CopyTo(made, gap + 1);
        return made;
    }

    public static byte[] Message(byte[] content, Wanted wanted, bool detached = true)
    {
        var message = new SignedCms(new ContentInfo(content), detached);
        var signer = new CmsSigner(SubjectIdentifierType.IssuerAndSerialNumber, wanted.By) { IncludeOption = X509IncludeOption.EndCertOnly, DigestAlgorithm = new Oid(wanted.Hash) };
        if (wanted.Signer is { } change) change(signer);
        else signer.SignedAttributes.Add(Names(wanted.By));
        message.ComputeSignature(signer);
        return message.Encode();
    }

    /// <summary>The attribute that names a certificate (RFC 5035).</summary>
    public static AsnEncodedData Names(X509Certificate2 certificate)
    {
        var named = new AsnWriter(AsnEncodingRules.DER);
        using (named.PushSequence()) using (named.PushSequence()) using (named.PushSequence()) named.WriteOctetString(SHA256.HashData(certificate.RawData));
        return new AsnEncodedData(new Oid("1.2.840.113549.1.9.16.2.47"), named.Encode());
    }

    public static string FieldOfAnna(int signature = 30) => $"<</Type /Annot /Subtype /Widget /FT /Sig /T (anna) /Rect [20 20 140 60] /P 3 0 R /V {signature} 0 R>>";

    /// <summary>Anna certifies the contract, and allows what the number says.</summary>
    public static byte[] Certified(int? level) => ByHand(Unsigned(), new Wanted(Anna) { More = $" /Reference [<</Type /SigRef /TransformMethod /DocMDP /TransformParams <</Type /TransformParams /V /1.2{(level is { } p ? $" /P {p}" : "")}>>>>]" },
        [(AnnaField, FieldOfAnna()), (Catalog, Contract()[0][..^2] + " /Perms <</DocMDP 30 0 R>>>>")]);

    /// <summary>Anna signs the contract and locks fields.</summary>
    public static byte[] Locking(string locks) => ByHand(Unsigned(), new Wanted(Anna) { More = $" /Reference [<</Type /SigRef /TransformMethod /FieldMDP /TransformParams <</Type /TransformParams /V /1.2 {locks}>>>>]" }, [(AnnaField, FieldOfAnna())]);

    /// <summary>A time stamp of some bytes, by the server of the tests.</summary>
    public static byte[] Stamp(byte[] content, TestTimeStampServer server)
    {
        var question = Rfc3161TimestampRequest.CreateFromHash(SHA256.HashData(content), HashAlgorithmName.SHA256, null, new byte[] { 7, 7 }, true);
        var answer = new AsnReader(server.Answer(question.Encode()), AsnEncodingRules.DER).ReadSequence();
        answer.ReadSequence();
        return answer.ReadEncodedValue().ToArray();
    }

    /// <summary>A time stamp for the whole file, in a field that shows nowhere, or something that is only half of one: by Ben where it does not stamp.</summary>
    public static byte[] Stamped(byte[] file, TestTimeStampServer server, string rect = "0 0 0 0", string more = "", string type = "DocTimeStamp", string format = "ETSI.RFC3161", string? catalog = null, bool stamps = true)
    {
        catalog = (catalog ?? Contract()[0]).Replace("9 0 R]", "9 0 R 41 0 R]");
        string page = PageBody.Replace("10 0 R]", "10 0 R 41 0 R]");
        return ByHand(file, new Wanted(Ben) { Format = format, Type = type, Value = stamps ? content => Stamp(content, server) : null },
            [(Catalog, catalog), (Page, page), (41, $"<</Type /Annot /Subtype /Widget /FT /Sig /T (stamp) /F 132 /Rect [{rect}] /P 3 0 R /V 40 0 R{more}>>")], number: 40);
    }
}
