using System.Diagnostics;
using System.Text;
using System.Xml.Linq;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>NUXPDF-249. An electronic invoice in one call.</summary>
public static class InvoiceTests
{
    private const string EN16931 = "urn:cen.eu:en16931:2017", XRechnung = EN16931 + "#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0";
    private static readonly DateTimeOffset Changed = new(2027, 1, 13, 9, 30, 0, TimeSpan.FromHours(1));

    /// <summary>As much of an invoice as says which profile it has. Null leaves the parameter out.</summary>
    internal static byte[] Xml(string? profile, string more = "") => Encoding.UTF8.GetBytes(Text(profile, more));

    private static string Text(string? profile, string more = "") => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <rsm:CrossIndustryInvoice xmlns:rsm="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:ram="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100">
          <rsm:ExchangedDocumentContext>
            <ram:BusinessProcessSpecifiedDocumentContextParameter><ram:ID>urn:fdc:peppol.eu:2017:poacc:billing:01:1.0</ram:ID></ram:BusinessProcessSpecifiedDocumentContextParameter>
            {(profile is null ? "" : $"<ram:GuidelineSpecifiedDocumentContextParameter><ram:ID>{profile}</ram:ID></ram:GuidelineSpecifiedDocumentContextParameter>")}
          </rsm:ExchangedDocumentContext>
          <rsm:ExchangedDocument><ram:ID>2027-0042</ram:ID></rsm:ExchangedDocument>{more}
        </rsm:CrossIndustryInvoice>
        """;

    private static PdfDocument Made(PdfALevel level = PdfALevel.None)
    {
        var doc = new Document { Title = "Invoice 2027-0042", PdfA = level };
        doc.AddSection().AddHeading("Invoice 2027-0042");
        var pdf = doc.Render();
        pdf.Reproducible = true;
        return pdf;
    }

    /// <summary>All that a file says of its invoice: name, relationship, kind, date and description of the attached file, the metadata, and the level of PDF/A.</summary>
    private static string Says(PdfDocument saved, byte[] xml)
    {
        var file = (PdfDictionary)saved.Catalog.GetArray("AF")!.Items.Single().Resolve();
        var stream = (PdfStream)file.GetDict("EF")!.Get("F")!;
        Assert.Equal(xml, stream.Decode());
        var pairs = saved.Catalog.GetDict("Names")!.GetDict("EmbeddedFiles")!.GetArray("Names")!;
        True(pairs.Count == 2 && ReferenceEquals(file, pairs.Items[1].Resolve()), "it is the one attached file");
        var xmp = XDocument.Parse(Encoding.UTF8.GetString(((PdfStream)saved.Catalog.Get("Metadata")!).Decode()));
        string Of(XNamespace space) => string.Join(",", xmp.Descendants().Where(e => e.Name.Namespace == space).Select(e => e.Name.LocalName + "=" + e.Value));
        return string.Join("|", file.GetText("UF"), file.GetName("AFRelationship"), stream.Dictionary.GetName("Subtype"), stream.Dictionary.GetDict("Params")!.GetText("ModDate"), file.GetText("Desc"),
            Of("urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#"), Of("http://www.aiim.org/pdfa/ns/id/"));
    }

    /// <summary>
    /// The table of Factur-X 1.10, written down a second time. Validators do not hold a file to all of it: a wrong relationship, and a profile
    /// in the metadata that the XML does not have, pass.
    /// </summary>
    [Theory]
    [InlineData(InvoiceProfile.Minimum, "urn:factur-x.eu:1p0:minimum", "MINIMUM", "factur-x.xml", "Data", "1.0")]
    [InlineData(InvoiceProfile.BasicWL, "urn:factur-x.eu:1p0:basicwl", "BASIC WL", "factur-x.xml", "Data", "1.0")]
    [InlineData(InvoiceProfile.Basic, "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic", "BASIC", "factur-x.xml", "Alternative", "1.0")]
    [InlineData(InvoiceProfile.EN16931, "urn:cen.eu:en16931:2017", "EN 16931", "factur-x.xml", "Alternative", "1.0")]
    [InlineData(InvoiceProfile.Extended, "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended", "EXTENDED", "factur-x.xml", "Alternative", "1.0")]
    [InlineData(InvoiceProfile.XRechnung, "urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0", "XRECHNUNG", "xrechnung.xml", "Alternative", "3.0")]
    public static void EachProfileGetsWhatTheStandardAsksFor(InvoiceProfile profile, string nameInXml, string level, string file, string relationship, string version)
    {
        string wanted = $"{file}|{relationship}|text/xml|D:20270113093000+01'00'|The invoice as data|DocumentType=INVOICE,DocumentFileName={file},Version={version},ConformanceLevel={level}|part=3,conformance=U";
        void Is(byte[] xml, InvoiceProfile? given)
        {
            var pdf = Made();
            pdf.AttachInvoice(xml, given, Changed);
            Equal(PdfALevel.A3u, pdf.PdfA);
            Equal(wanted, Says(RoundTrip(pdf), xml), $"given: {given}");
        }
        Is(Xml(nameInXml), null);
        Is(Xml(nameInXml), profile);
        Is(Xml($"\n  {nameInXml} "), null);
        // A name that NuxPdf does not know, or none: the program says it.
        if (profile != InvoiceProfile.XRechnung)
        {
            Is(Xml("urn:example:own"), profile);
            Is(Xml(null), profile);
        }
        foreach (var other in Enum.GetValues<InvoiceProfile>().Where(other => other != profile))
        {
            string message = Assert.Throws<ArgumentException>("profile", () => Made().AttachInvoice(Xml(nameInXml), other)).Message;
            Assert.StartsWith($"The XML of the invoice says that its profile is {level} (\"{nameInXml}\"), and profile says ", message);
        }
    }

    [Fact]
    public static void EveryProfileIsInTheTable() => Equal(6, Enum.GetValues<InvoiceProfile>().Length, "a new one gets a line in the test above");

    [Theory]
    [InlineData(EN16931 + "#compliant#urn:xeinkauf.de:kosit:xrechnung")]
    [InlineData(EN16931 + "#compliant#urn:other")]
    [InlineData("urn:factur-x.eu:1p0:minimum_2")]
    public static void AnotherNameIsNotKnown(string name) =>
        Assert.Contains($"names the profile \"{name}\", which NuxPdf does not know", Assert.Throws<ArgumentException>("xml", () => Made().AttachInvoice(Xml(name))).Message);

    /// <summary>The metadata has the version of XRechnung itself, and not the 1.0 of the other profiles.</summary>
    [Theory]
    [InlineData(XRechnung, null, "3.0")]
    [InlineData(XRechnung + "#conformant#urn:xeinkauf.de:kosit:extension:xrechnung_3.0", null, "3.0")]
    [InlineData(EN16931 + "#compliant#urn:xeinkauf.de:kosit:xrechnung_3.1", null, "3.1")]
    [InlineData(EN16931 + "#compliant#urn:xeinkauf.de:kosit:xrechnung_12.10", InvoiceProfile.XRechnung, "12.10")]
    // As versions before 3.0 were named: only with the profile beside it.
    [InlineData(EN16931 + "#compliant#urn:xoev-de:kosit:standard:xrechnung_2.3", InvoiceProfile.XRechnung, "2.3")]
    public static void TheVersionOfXRechnungIsTheOneInTheXml(string name, InvoiceProfile? given, string version)
    {
        var pdf = Made();
        pdf.AttachInvoice(Xml(name), given);
        Assert.Contains($"|DocumentType=INVOICE,DocumentFileName=xrechnung.xml,Version={version},ConformanceLevel=XRECHNUNG|", Says(RoundTrip(pdf), Xml(name)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("3")]
    [InlineData("3.")]
    [InlineData(".0")]
    [InlineData("3.0.1")]
    [InlineData("3p0")]
    [InlineData("03.00")]
    [InlineData("3.00")]
    [InlineData("3.0 beta")]
    [InlineData("\u0663.0")]
    [InlineData("123456789.0")]
    [InlineData("#conformant#urn:xeinkauf.de:kosit:extension:xrechnung_3.0")]
    public static void AnXRechnungWithoutAVersionIsRefused(string end)
    {
        string name = EN16931 + "#compliant#urn:xeinkauf.de:kosit:xrechnung_" + end;
        foreach (InvoiceProfile? given in new InvoiceProfile?[] { null, InvoiceProfile.XRechnung })
        {
            var pdf = Made();
            Assert.StartsWith($"The metadata of an XRechnung has to say its version, and the XML of the invoice names the profile \"{name}\", which has none.",
                Assert.Throws<ArgumentException>("xml", () => pdf.AttachInvoice(Xml(name), given)).Message);
            AsItWas(pdf, Made());
        }
    }

    [Fact]
    public static void TheProfileXRechnungAloneIsNotEnough()
    {
        Assert.Contains("the XML of the invoice does not name its profile. Have", Assert.Throws<ArgumentException>("xml", () => Made().AttachInvoice(Xml(null), InvoiceProfile.XRechnung)).Message);
        Assert.Contains("names the profile \"urn:example:own\", which has none", Assert.Throws<ArgumentException>("xml", () => Made().AttachInvoice(Xml("urn:example:own"), InvoiceProfile.XRechnung)).Message);
    }

    [Fact]
    public static void TheXmlIsReadInAnyEncodingAndKeptAsItIs()
    {
        foreach (var encoding in new Encoding[] { new UTF8Encoding(true), Encoding.Unicode, Encoding.BigEndianUnicode })
        {
            byte[] xml = [.. encoding.GetPreamble(), .. encoding.GetBytes(Text(EN16931).Replace("UTF-8", encoding.WebName, StringComparison.Ordinal))];
            var pdf = Made();
            pdf.AttachInvoice(xml);
            Assert.Contains("ConformanceLevel=EN 16931", Says(RoundTrip(pdf), xml));
        }
    }

    /// <summary>The steps of the guide page pdf-a.md, for who needs another relationship.</summary>
    [Fact]
    public static void TheStepsOfTheGuideSayTheSame()
    {
        var (once, steps) = (Made(), Made(PdfALevel.A3u));
        once.AttachInvoice(Xml(EN16931), modified: Changed);
        steps.AttachFile("factur-x.xml", Xml(EN16931), "text/xml", PdfAttachmentRelationship.Alternative, "The invoice as data", Changed);
        steps.AddMetadata("urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#", "fx", new Dictionary<string, string>
        {
            ["DocumentType"] = "INVOICE", ["DocumentFileName"] = "factur-x.xml", ["Version"] = "1.0", ["ConformanceLevel"] = "EN 16931",
        });
        var (one, other) = (RoundTrip(once), RoundTrip(steps));
        Equal(Says(other, Xml(EN16931)), Says(one, Xml(EN16931)));
        // The name of the description is the one thing that differs.
        static string Packet(PdfDocument pdf) => Encoding.UTF8.GetString(((PdfStream)pdf.Catalog.Get("Metadata")!).Decode());
        const string Named = "<pdfaSchema:schema>Factur-X PDFA Extension Schema<", Plain = "<pdfaSchema:schema>fx<";
        Assert.Contains(Named, Packet(one));
        Equal(Packet(other), Packet(one).Replace(Named, Plain, StringComparison.Ordinal));
    }

    [Fact]
    public static void WithoutADateItIsTheTimeOfTheCall()
    {
        var before = DateTimeOffset.Now.AddSeconds(-1);
        var pdf = Made();
        pdf.AttachInvoice(Xml(EN16931));
        var date = PdfDocumentInfo.ParseDate(Says(RoundTrip(pdf), Xml(EN16931)).Split('|')[3])!.Value;
        True(date >= before && date <= DateTimeOffset.Now, $"{date}");
    }

    [Fact]
    public static void AHundredElementsInOneAnotherAreTaken()
    {
        // Beneath the outermost one, and with a text in the last or without.
        static byte[] Deep(int more, string text) => Xml(EN16931, string.Concat(Enumerable.Repeat("<a>", more)) + text + string.Concat(Enumerable.Repeat("</a>", more)));
        foreach (string text in new[] { "", "text" })
        {
            Made().AttachInvoice(Deep(99, text));
            Assert.Throws<ArgumentException>("xml", () => Made().AttachInvoice(Deep(100, text)));
        }
    }

    [Fact]
    public static void TheSameNameTwiceOrInPiecesIsOneName()
    {
        foreach (string name in new[] { EN16931 + "</ram:ID><ram:ID>" + EN16931, "urn:cen.eu:<!-- -->en16931<![CDATA[:2017]]>" })
        {
            var pdf = Made();
            pdf.AttachInvoice(Xml(name));
            Assert.Contains("ConformanceLevel=EN 16931", Says(RoundTrip(pdf), Xml(name)));
        }
    }

    [Fact]
    public static void OtherAttachedFilesAndPropertiesStay()
    {
        var pdf = Made();
        pdf.AttachFile("hours.csv", "1"u8.ToArray());
        pdf.AddMetadata("urn:example:own#", "own", new Dictionary<string, string> { ["Kind"] = "A" });
        pdf.AttachInvoice(Xml(EN16931));
        pdf.AttachFile("terms.txt", "2"u8.ToArray());
        var saved = RoundTrip(pdf);
        Equal(3, saved.Catalog.GetArray("AF")!.Count);
        Assert.Contains("<own:Kind>A</own:Kind>", Encoding.UTF8.GetString(((PdfStream)saved.Catalog.Get("Metadata")!).Decode()));
    }

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static readonly Dictionary<string, (byte[] Xml, string Says)> Refused = new()
    {
        ["nothing"] = ([], "The data of the invoice cannot be read as XML: Root element is missing."),
        ["a PDF"] = (Made().ToArray(), "The data of the invoice cannot be read as XML: Data at the root level is invalid. Line 1, position 1."),
        ["cut short"] = (Xml(EN16931)[..^10], "The data of the invoice cannot be read as XML: "),
        ["no name of a profile"] = (Xml(null), "The XML of the invoice does not name its profile (GuidelineSpecifiedDocumentContextParameter)."),
        ["an empty name"] = (Xml(" "), "The XML of the invoice does not name its profile "),
        ["the name in another place"] = (Xml(null, "<ram:Own>" + "<ram:GuidelineSpecifiedDocumentContextParameter><ram:Own><ram:ID>" + EN16931 + "</ram:ID></ram:Own></ram:GuidelineSpecifiedDocumentContextParameter>" + "</ram:Own>"), "The XML of the invoice does not name its profile "),
        ["UBL"] = (Bytes("<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\"/>"), "This one is UBL, the other form of XRechnung, which is sent as it is, without a PDF around it."),
        ["ZUGFeRD 1.0"] = (Bytes("<CrossIndustryDocument xmlns=\"urn:ferd:CrossIndustryDocument:invoice:1p0\"/>"), "The XML begins with <CrossIndustryDocument> of \"urn:ferd:CrossIndustryDocument:invoice:1p0\", and an invoice that goes into a PDF begins with <CrossIndustryInvoice> of "),
        ["the right name of another namespace"] = (Bytes("<CrossIndustryInvoice/>"), "The XML begins with <CrossIndustryInvoice> of \"\""),
        ["a DTD"] = (Bytes("<!DOCTYPE a [<!ENTITY b 'c'>]>" + Text(EN16931)[Text(EN16931).IndexOf("<rsm:", StringComparison.Ordinal)..]), "The XML of the invoice has a document type (<!DOCTYPE ...>), which an invoice does not have"),
        ["an entity of its own"] = (Xml("&own;"), "The data of the invoice cannot be read as XML: Reference to undeclared entity 'own'."),
        ["elements in the name"] = (Xml("a<b>c</b>"), "The XML of the invoice has the element <b> where the name of its profile has to be "),
        ["too deep"] = (Xml(EN16931, string.Concat(Enumerable.Repeat("<a>", 101)) + string.Concat(Enumerable.Repeat("</a>", 101))), "elements nested more than 100 deep"),
        ["too large"] = (new byte[20_000_001], "has 20,000,001 bytes, and NuxPdf takes at most 20,000,000."),
        // Encodings that do not exist: windows-1252 is read in a program that has registered it, as TextStringTests does for all tests of the run.
        ["windows-1259"] = (Encoding.Latin1.GetBytes(Text(EN16931, "<!-- Müller -->").Replace("UTF-8", "windows-1259", StringComparison.Ordinal)), "The XML of the invoice says that it is written in \"windows-1259\", an encoding that is not read here. Have the program that makes it write it as UTF-8."),
        ["ISO-8859-17"] = (Encoding.Latin1.GetBytes(Text(EN16931).Replace("UTF-8", "ISO-8859-17", StringComparison.Ordinal)), "says that it is written in \"ISO-8859-17\", an encoding"),
        ["the name in another part of the invoice"] = (Bytes(Text(EN16931).Replace("rsm:ExchangedDocumentContext", "rsm:ExchangedDocument", StringComparison.Ordinal)), "The XML of the invoice does not name its profile "),
        ["the context in another namespace"] = (Bytes(Text(EN16931).Replace("rsm:ExchangedDocumentContext", "ram:ExchangedDocumentContext", StringComparison.Ordinal)), "The XML of the invoice does not name its profile "),
        ["the parameter in another namespace"] = (Bytes(Text(EN16931).Replace("ram:GuidelineSpecified", "rsm:GuidelineSpecified", StringComparison.Ordinal)), "The XML of the invoice does not name its profile "),
        ["the ID in another namespace"] = (Xml("</ram:ID><rsm:ID>" + EN16931 + "</rsm:ID><ram:ID>"), "The XML of the invoice does not name its profile "),
        ["two names"] = (Xml(EN16931 + "</ram:ID><ram:ID>urn:factur-x.eu:1p0:minimum"), $"The XML of the invoice names two profiles, \"{EN16931}\" and \"urn:factur-x.eu:1p0:minimum\", and an invoice has one."),
        ["white space that is none in XML"] = (Xml(EN16931 + "\u00A0"), "which NuxPdf does not know"),
        ["an endless name"] = (Bytes("<" + new string('a', 1_000_000) + "></b>"), "aaa...> of \"\""),
        ["an endless name of a profile"] = (Xml(new string('a', 1_000_000)), "aaa...\", which NuxPdf does not know"),
        ["an endless name in a message"] = (Xml(EN16931, "<" + new string('a', 1_000_000) + "></b>"), "aaa..."),
    };

    public static TheoryData<string> AllRefused => new(Refused.Keys);

    /// <summary>The document is saved as one that never saw the call, and takes the right invoice after it.</summary>
    [Theory]
    [MemberData(nameof(AllRefused))]
    public static void WhatIsNoInvoiceIsRefusedAndTheDocumentIsAsItWas(string what)
    {
        var (xml, says) = Refused[what];
        var pdf = Made();
        string message = Assert.Throws<ArgumentException>("xml", () => pdf.AttachInvoice(xml)).Message;
        Assert.Contains(says, message);
        True(message.Length < 700, $"a message of {message.Length} characters");
        AsItWas(pdf, Made());
    }

    private static void AsItWas(PdfDocument pdf, PdfDocument untouched)
    {
        Equal(untouched.PdfA, pdf.PdfA);
        Assert.Equal(untouched.ToArray(), pdf.ToArray());
        if (pdf.PdfA == PdfALevel.A2u) return;
        pdf.AttachInvoice(Xml(EN16931), modified: Changed);
        Assert.Contains("ConformanceLevel=EN 16931", Says(RoundTrip(pdf), Xml(EN16931)));
    }

    [Fact]
    public static void AWrongCallLeavesTheDocumentAsItWas()
    {
        var pdf = Made();
        Assert.Throws<ArgumentNullException>("xml", () => pdf.AttachInvoice(null!));
        Assert.Throws<ArgumentOutOfRangeException>("profile", () => pdf.AttachInvoice(Xml(EN16931), (InvoiceProfile)99));
        Assert.Throws<ArgumentException>("profile", () => pdf.AttachInvoice(Xml(EN16931), InvoiceProfile.Extended));
        AsItWas(pdf, Made());

        pdf = Made(PdfALevel.A2u);
        Assert.Contains("An electronic invoice is PDF/A-3, and PdfA is PdfALevel.A2u", Assert.Throws<InvalidOperationException>(() => pdf.AttachInvoice(Xml(EN16931))).Message);
        AsItWas(pdf, Made(PdfALevel.A2u));
    }

    [Fact]
    public static void ADocumentTakesOneInvoice()
    {
        void Refuses(Action<PdfDocument> first)
        {
            var (pdf, other) = (Made(), Made());
            first(pdf);
            first(other);
            Assert.StartsWith("The document has the XML of an invoice already", Assert.Throws<InvalidOperationException>(() => pdf.AttachInvoice(Xml(XRechnung))).Message);
            Equal(other.PdfA, pdf.PdfA);
            Assert.Equal(other.ToArray(), pdf.ToArray());
        }
        Refuses(pdf => pdf.AttachInvoice(Xml(EN16931), modified: Changed));
        Refuses(pdf => pdf.AttachInvoice(Xml(XRechnung), modified: Changed));
        // Step by step, or half of it.
        Refuses(pdf => pdf.AttachFile("factur-x.xml", []));
        Refuses(pdf => pdf.AttachFile("xrechnung.xml", []));
        Refuses(pdf => pdf.AddMetadata("urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#", "fx", new Dictionary<string, string> { ["Version"] = "1.0" }));
    }

    [Fact]
    public static void ADocumentThatWasOpenedIsRefusedInTheCall()
    {
        byte[] file = Made().ToArray();
        var (pdf, untouched) = (PdfDocument.Open(file), PdfDocument.Open(file));
        pdf.Reproducible = untouched.Reproducible = true;
        string message = Assert.Throws<InvalidOperationException>(() => pdf.AttachInvoice(Xml(EN16931))).Message;
        Assert.StartsWith("The document was opened from a file, and cannot be made an electronic invoice.", message);
        Equal(PdfALevel.None, pdf.PdfA);
        True(pdf.AsOpened, "nothing in it was touched");
        Assert.Equal(untouched.ToArray(), pdf.ToArray());
    }

    /// <summary>What else PDF/A asks for is found by the save, as without an invoice.</summary>
    [Fact]
    public static void AFontThatIsNotInTheFileStopsTheSave()
    {
        var pdf = new PdfDocument();
        pdf.AddPage().Graphics.DrawString("Invoice", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 72, 72);
        pdf.AttachInvoice(Xml(EN16931));
        Assert.Contains("has text in Helvetica", Assert.Throws<InvalidOperationException>(() => pdf.ToArray()).Message);
    }

    [Fact]
    public static void NothingOutsideTheXmlIsRead()
    {
        string secret = Path.GetTempFileName();
        try
        {
            File.WriteAllText(secret, EN16931);
            string root = Text("&own;")[Text("&own;").IndexOf("<rsm:", StringComparison.Ordinal)..];
            foreach (string dtd in new[] { $"[<!ENTITY own SYSTEM \"{new Uri(secret)}\">]", $"SYSTEM \"{new Uri(secret)}\"" })
                Assert.Contains("has a document type", Assert.Throws<ArgumentException>("xml", () => Made().AttachInvoice(Bytes($"<!DOCTYPE a {dtd}>{root}"))).Message);
        }
        finally { File.Delete(secret); }
    }

    /// <summary>The largest XML that is taken, of the kinds that cost most, answers in seconds. Measured: 2.5 s and less.</summary>
    [Theory]
    [InlineData("attributes")]
    [InlineData("names")]
    [InlineData("depth")]
    public static void HostileXmlIsAnsweredSoon(string kind)
    {
        var more = new StringBuilder(kind == "attributes" ? "<a" : "");
        for (int i = 0; more.Length < 19_900_000; i++) more.Append(kind switch { "attributes" => $" a{i}=\"\"", "names" => $"<a{i}/>", _ => "<a>" });
        byte[] xml = Xml(null, more + (kind == "attributes" ? "/>" : ""));
        var watch = Stopwatch.StartNew();
        Assert.Throws<ArgumentException>("xml", () => Made().AttachInvoice(xml));
        True(watch.Elapsed.TotalSeconds < 40, $"{kind}: {watch.Elapsed}");
    }

    /// <summary>Damaged XML is taken, or refused with the one kind of exception.</summary>
    [Fact]
    public static void DamagedXmlThrowsNothingElse()
    {
        byte[] whole = Xml(EN16931, "<ram:Note a='1'>&#8364; <![CDATA[x]]><!-- c --><?p q?></ram:Note>");
        var random = new Random(249);
        int refused = 0;
        void Try(byte[] xml)
        {
            try { new PdfDocument().AttachInvoice(xml); }
            catch (ArgumentException e) when (e.GetType() == typeof(ArgumentException) && e.ParamName == "xml") { refused++; }
        }
        for (int length = 0; length < whole.Length; length++) Try(whole[..length]);
        Equal(whole.Length, refused, "each that was cut short is refused");
        for (int i = 0; i < 20_000; i++)
        {
            byte[] xml = [.. whole];
            for (int n = random.Next(1, 4); n > 0; n--) xml[random.Next(xml.Length)] = (byte)random.Next(256);
            Try(xml);
        }
    }
}
