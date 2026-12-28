using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

// A value of the document information that is changed or cleared is in no property of the XMP any more that repeats
// it, and what stays is said (NUXPDF-164). The old values here have words that nothing else in the files has. They
// are looked for in the bytes of the saved file with every stream unpacked, in each way a text can be written.
public static partial class MetadataTests
{
    /// <summary>The document information of the files here: each value has marks, words with ZQ in them, of its own.</summary>
    private static readonly (string Key, string Value)[] Marked =
    {
        ("Title", "ZQTIT & co"), ("Author", "ZQAUT"), ("Subject", "ZQSUB one"), ("Keywords", "ZQKEYA, ZQKEYB; ZQKEYC two"),
        ("Creator", "ZQCRE"), ("Producer", "ZQPRO"), ("CreationDate", "D:19870605040302Z"), ("ModDate", "D:19880706050403Z"),
    };

    private static readonly Dictionary<string, string[]> Marks = new()
    {
        ["Title"] = ["ZQTIT"], ["Author"] = ["ZQAUT"], ["Subject"] = ["ZQSUB"], ["Keywords"] = ["ZQKEYA", "ZQKEYB", "ZQKEYC"],
        ["Creator"] = ["ZQCRE"], ["Producer"] = ["ZQPRO"], ["CreationDate"] = ["19870605", "1987-06-05"],
    };

    private const string Namespaces = "xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:pdf=\"http://ns.adobe.com/pdf/1.3/\" xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\" xmlns:ex=\"http://example.org/\"";

    private static readonly Dictionary<string, string> MarkedForms = new()
    {
        ["elements"] = Wrapped($"""
            <x:xmpmeta xmlns:x="adobe:ns:meta/">
             <rdf:RDF {Namespaces}>
              <rdf:Description rdf:about="">
               <dc:title>
                <rdf:Alt>
                 <rdf:li xml:lang="x-default">ZQTIT &amp; co</rdf:li>
                 <rdf:li xml:lang="de">ZQTIT und Partner</rdf:li>
                </rdf:Alt>
               </dc:title>
               <dc:creator><rdf:Seq><rdf:li>ZQAUT</rdf:li><rdf:li>ZQAUT the second</rdf:li></rdf:Seq></dc:creator>
               <dc:description><rdf:Alt><rdf:li xml:lang="x-default">ZQSUB one</rdf:li><rdf:li xml:lang="fr">ZQSUB un</rdf:li></rdf:Alt></dc:description>
               <dc:subject>
                <rdf:Bag>
                 <rdf:li>unrelated</rdf:li>
                 <rdf:li>zqkeya</rdf:li>
                 <rdf:li>ZQKEYB; ZQKEYC</rdf:li>
                 <rdf:li><![CDATA[ZQSUB  one]]></rdf:li>
                 <rdf:li rdf:parseType="Resource"><rdf:value>two</rdf:value><ex:by>ZQKEYC</ex:by></rdf:li>
                </rdf:Bag>
               </dc:subject>
               <dc:date><rdf:Seq><rdf:li>1987-06-05T06:03:02+02:00</rdf:li><rdf:li>1987-06-05</rdf:li><rdf:li>1987-06-05T04:03Z</rdf:li><rdf:li>1999-01-01</rdf:li></rdf:Seq></dc:date>
               <pdf:Keywords>ZQKEYA, ZQKEYB; ZQKEYC two</pdf:Keywords>
               <pdf:Producer>ZQPRO</pdf:Producer>
               <xmp:CreatorTool>ZQCRE</xmp:CreatorTool>
               <xmp:CreateDate>1987-06-05T04:03:02Z</xmp:CreateDate>
               <ex:kept>kept as it is</ex:kept>
              </rdf:Description>
             </rdf:RDF>
            </x:xmpmeta>
            """),
        ["attributes"] = Wrapped($"""
            <x:xmpmeta xmlns:x="adobe:ns:meta/">
             <rdf:RDF {Namespaces}>
              <rdf:Description rdf:about="" pdf:Keywords="ZQKEYA, ZQKEYB; ZQKEYC two" pdf:Producer='ZQPRO' xmp:CreatorTool="ZQCRE" xmp:CreateDate="1987-06-05T04:03:02Z"
                dc:title="ZQTIT &amp; co" dc:creator="ZQAUT" dc:description="ZQSUB one" dc:subject="ZQKEYA" dc:date="1987-06-05" ex:kept="kept as it is"/>
              <rdf:Description rdf:about="">
               <pdf:Producer rdf:value="ZQPRO"/>
               <dc:subject>ZQKEYB</dc:subject>
               <dc:subject>unrelated</dc:subject>
               <dc:creator><rdf:Seq><rdf:li ex:note="ZQAUT">ZQAUT</rdf:li></rdf:Seq></dc:creator>
              </rdf:Description>
             </rdf:RDF>
            </x:xmpmeta>
            """),
        // As Acrobat 5 and the programs of its time wrote it.
        ["early names"] = Wrapped($"""
            <rdf:RDF {Namespaces} xmlns:xap="http://ns.adobe.com/xap/1.0/">
             <rdf:Description about="" pdf:Title="ZQTIT &amp; co" pdf:Author="ZQAUT" pdf:Subject="ZQSUB one" pdf:Creator="ZQCRE" pdf:CreationDate="1987-06-05T04:03:02Z" pdf:ModDate="1988-07-06T05:04:03Z"/>
             <rdf:Description about="">
              <pdf:Keywords>ZQKEYA, ZQKEYB; ZQKEYC two</pdf:Keywords>
              <pdf:Producer>ZQPRO</pdf:Producer>
              <xap:Title><rdf:Alt><rdf:li xml:lang="x-default">ZQTIT &amp; co</rdf:li></rdf:Alt></xap:Title>
              <xap:Author>ZQAUT</xap:Author>
              <xap:Description>ZQSUB one</xap:Description>
              <xap:Keywords><rdf:Bag><rdf:li>ZQKEYA</rdf:li></rdf:Bag></xap:Keywords>
              <xap:CreateDate>1987-06-05T04:03:02Z</xap:CreateDate>
              <ex:kept>kept as it is</ex:kept>
              <dc:subject><rdf:Bag><rdf:li>unrelated</rdf:li></rdf:Bag></dc:subject>
             </rdf:Description>
            </rdf:RDF>
            """),
    };

    /// <summary>Whether a mark is in the file, in a stream or outside one: as it is, in hexadecimal, and either in UTF-16 too.</summary>
    private static bool HasMark(byte[] file, string mark)
    {
        var everything = new List<byte[]> { file };
        for (int at = 0; (at = file.AsSpan(at).IndexOf("stream\n"u8) is >= 0 and int next ? at + next + 7 : -1) >= 0;)
        {
            int length = file.AsSpan(at).IndexOf("endstream"u8);
            if (length < 0) break;
            try
            {
                using var unpacked = new MemoryStream();
                using (var zlib = new System.IO.Compression.ZLibStream(new MemoryStream(file, at, length), System.IO.Compression.CompressionMode.Decompress)) zlib.CopyTo(unpacked);
                everything.Add(unpacked.ToArray());
            }
            catch (InvalidDataException) { }     // it is not packed, and is in the file as it is
            at += length + 9;
        }
        foreach (var encoding in new[] { Encoding.Latin1, Encoding.BigEndianUnicode, Encoding.Unicode })
        {
            byte[] plain = encoding.GetBytes(mark);
            string hex = Convert.ToHexString(plain);
            foreach (byte[] bytes in everything)
                if (Holds(bytes, plain) || Holds(bytes, Encoding.ASCII.GetBytes(hex)) || Holds(bytes, Encoding.ASCII.GetBytes(hex.ToLowerInvariant()))) return true;
        }
        return false;
    }

    private static void Change(PdfDocument doc, string key, bool clear)
    {
        switch (key)
        {
            case "Title": doc.Info.Title = clear ? null : "New title"; break;
            case "Author": doc.Info.Author = clear ? null : "New author"; break;
            case "Subject": doc.Info.Subject = clear ? null : "New subject"; break;
            case "Keywords": doc.Info.Keywords = clear ? null : "new, words <here>"; break;
            case "Creator": doc.Info.Creator = clear ? null : "New creator"; break;
            case "Producer": doc.Info.Producer = clear ? null : "New producer"; break;
            case "CreationDate": doc.Info.CreationDate = clear ? null : new DateTimeOffset(2020, 2, 3, 4, 5, 6, TimeSpan.Zero); break;
        }
    }

    public static TheoryData<string, string, string> FormsAndKeys
    {
        get
        {
            var data = new TheoryData<string, string, string>();
            foreach (string form in MarkedForms.Keys)
                foreach (string key in Marks.Keys)
                    foreach (string encoding in form == "elements" ? new[] { "utf-8", "utf-16BE", "utf-16" } : new[] { "utf-8" }) data.Add(form, key, encoding);
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(FormsAndKeys))]
    public static void AnOldValueIsNowhereOnceItIsChangedOrCleared(string form, string key, string encoding)
    {
        var inEncoding = Encoding.GetEncoding(encoding);
        byte[] file = FileWith(inEncoding.GetBytes(MarkedForms[form]), Marked);
        foreach (bool compressed in new[] { false, true })
            foreach (bool clear in new[] { true, false })
            {
                var doc = PdfDocument.Open(compressed ? FileWith(inEncoding.GetBytes(MarkedForms[form]), Marked, compressed: true) : file);
                Change(doc, key, clear);
                byte[] saved = doc.ToArray();
                Equal(0, doc.Warnings.Count, "warnings:");
                foreach (var (other, marks) in Marks)
                    foreach (string mark in marks)
                        // The date is written in one of two ways in each place, and the marks of the other values stay.
                        if (other == key) True(!HasMark(saved, mark), $"{key} {(clear ? "cleared" : "changed")}: {mark} is not in the file");
                        else if (other != "CreationDate") True(HasMark(saved, mark), $"{key} {(clear ? "cleared" : "changed")}: {mark}, of {other}, still is");
                True(HasMark(saved, "kept as it is") && HasMark(saved, "unrelated"), "what has nothing to do with it stays");
                _ = new Packet(Packet.BytesOf(PdfDocument.Open(saved)), inEncoding);     // well-formed
            }
    }

    public static TheoryData<string> AllForms => new(Forms.Keys.Concat(MarkedForms.Keys));

    [Theory]
    [MemberData(nameof(AllForms))]
    public static void EveryValueCanBeChangedOrClearedAtOnce(string form)
    {
        // Several changes meet in one packet, some in one list. None may get in the way of another.
        bool marked = MarkedForms.TryGetValue(form, out string? packet);
        foreach (bool clear in new[] { true, false })
        {
            var doc = PdfDocument.Open(FileWith(Encoding.UTF8.GetBytes(packet ?? Forms[form]), marked ? Marked : Information));
            doc.Info.ModificationDate = Modified;
            foreach (string key in Marks.Keys) Change(doc, key, clear);
            byte[] saved = doc.ToArray();
            // Without a title a file is not PDF/UA (NUXPDF-231).
            Equal(clear && (packet ?? Forms[form]).Contains("pdfua/ns/id") ? "ConformanceMarkRemoved" : "", string.Join(",", doc.Warnings.Select(w => w.Kind)), "warnings:");
            var back = PdfDocument.Open(saved);
            Agree(back, Packet.Of(back));
            foreach (string mark in Marks.Values.SelectMany(marks => marks).Append("Old title").Append("Old author").Append("Alter Titel").Append("Old subject"))
                True(!HasMark(saved, mark), $"{form}: {mark} is not in the file");
        }
    }

    private static string Subjects(PdfDocument doc) =>
        string.Join(" | ", Packet.Of(PdfDocument.Open(doc.ToArray())).All("dc:subject/rdf:Bag/rdf:li").Cast<System.Xml.XmlNode>().Select(item => item.InnerText));

    [Fact]
    public static void TheNewKeywordsAndSubjectTakeThePlaceOfTheOldAmongTheSubjects()
    {
        PdfDocument Open() => PdfDocument.Open(FileWith(Encoding.UTF8.GetBytes(MarkedForms["elements"]), Marked));
        var doc = Open();
        doc.Info.Keywords = "new, words <here>;; new";
        Equal("unrelated | new | words <here> | ZQSUB  one", Subjects(doc));
        doc.Info.Keywords = "last";
        Equal("unrelated | last | ZQSUB  one", Subjects(doc), "after a second save:");
        doc.Info.Keywords = null;
        doc.Info.Subject = "The new, whole";
        Equal("unrelated | The new, whole", Subjects(doc), "both at once:");

        // A list with nothing but the old keywords goes whole, as an empty one says nothing.
        doc = PdfDocument.Open(FileWith(Encoding.UTF8.GetBytes(MarkedForms["elements"].Replace("<rdf:li>unrelated</rdf:li>", "").Replace("<rdf:li><![CDATA[ZQSUB  one]]></rdf:li>", "")), Marked));
        doc.Info.Keywords = "";
        Equal(0, Packet.Of(PdfDocument.Open(doc.ToArray())).All("dc:subject").Count, "lists of subjects:");

        // Words of the subject that are a subject by themselves are not the old subject.
        doc = PdfDocument.Open(FileWith(Encoding.UTF8.GetBytes(MarkedForms["elements"].Replace(">unrelated<", ">one<")), Marked));
        doc.Info.Subject = null;
        Equal("one | zqkeya | ZQKEYB; ZQKEYC | twoZQKEYC", Subjects(doc));
    }

    [Theory]
    [InlineData("in the document information", "ZQKEYA", "")]
    [InlineData("in an element", null, "><pdf:Keywords>ZQKEYA</pdf:Keywords")]
    [InlineData("in an attribute", null, " pdf:Keywords='ZQKEYA'")]
    [InlineData("under its early name", null, "><xmp:Keywords><rdf:Bag><rdf:li>ZQKEYA</rdf:li></rdf:Bag></xmp:Keywords")]
    public static void TheSubjectsAreComparedWithTheKeywordsOfBothPlaces(string where, string? information, string inPacket)
    {
        string packet = Wrapped($"<rdf:RDF {Namespaces}><rdf:Description{inPacket}><dc:subject><rdf:Bag><rdf:li>ZQKEYA</rdf:li><rdf:li>unrelated</rdf:li></rdf:Bag></dc:subject></rdf:Description></rdf:RDF>");
        var doc = PdfDocument.Open(FileWith(Encoding.UTF8.GetBytes(packet), information is null ? null : new[] { ("Keywords", information) }));
        doc.Info.Keywords = null;
        Equal("unrelated", Subjects(doc), where);
    }

    /// <summary>A file whose packet has these properties, and the items of a list of subjects.</summary>
    private static PdfDocument WithSubjects(string properties, string[] subjects, params (string Key, string Value)[] information) =>
        PdfDocument.Open(FileWith(Encoding.UTF8.GetBytes(Wrapped($"<rdf:RDF {Namespaces}><rdf:Description>{properties}<dc:subject><rdf:Bag>{string.Concat(subjects.Select(subject => subject.StartsWith('<') ? subject : $"<rdf:li>{subject}</rdf:li>"))}</rdf:Bag></dc:subject></rdf:Description></rdf:RDF>")), information));

    [Fact]
    public static void KeywordsThatOnlyTheSubjectsHaveGoWithAllOfThem()
    {
        string[] subjects = ["Form 12", "tax"];
        var doc = WithSubjects("", subjects);
        doc.Info.Keywords = null;
        Equal(0, Packet.Of(PdfDocument.Open(doc.ToArray())).All("dc:subject").Count, "lists of subjects once the keywords are cleared:");

        doc = WithSubjects("", subjects);
        doc.Info.Keywords = "";
        Equal(0, Packet.Of(PdfDocument.Open(doc.ToArray())).All("dc:subject").Count, "lists of subjects once they are an empty text:");

        doc = WithSubjects("", subjects);
        doc.Info.Keywords = "new";
        Equal("Form 12 | tax", Subjects(doc), "with new keywords nothing says which of them are old:");

        // A reproducible save starts from the packet of the file again, where they are the keywords.
        doc.Reproducible = true;
        doc.Info.Keywords = null;
        Equal(0, Packet.Of(PdfDocument.Open(doc.ToArray())).All("dc:subject").Count, "lists of subjects in a reproducible save after another one:");

        // The keywords are known, so the other item is something else. Clearing them again, or saving again, takes no more.
        foreach (bool reproducible in new[] { false, true })
        {
            doc = WithSubjects("", subjects, ("Keywords", "tax"));
            doc.Reproducible = reproducible;
            doc.Info.Keywords = null;
            Equal("Form 12", Subjects(doc));
            Equal("Form 12", Subjects(doc), "after a second save:");
            doc.Info.Keywords = null;
            Equal("Form 12", Subjects(doc), "cleared once more:");
            doc.Info.Keywords = "";
            Equal("Form 12", Subjects(doc), "and set to an empty text:");
        }
    }

    [Fact]
    public static void ASubjectWithAnotherWordOrThatAKeywordNamesStays()
    {
        var doc = WithSubjects("", ["a", "Vitamin A", "A history", "A, a"], ("Keywords", "a"));
        doc.Info.Keywords = null;
        Equal("Vitamin A | A history", Subjects(doc));

        // The subject was "Report", and so is a keyword that is still there: in the packet, in the document information, or a new one.
        doc = WithSubjects("<pdf:Keywords>report, tax</pdf:Keywords>", ["report", "tax"], ("Subject", "Report"));
        doc.Info.Subject = "Minutes";
        Equal("report | tax", Subjects(doc), "a keyword of the packet:");
        doc = WithSubjects("", ["report", "tax"], ("Subject", "Report"), ("Keywords", "report, tax"));
        doc.Info.Subject = "Minutes";
        Equal("report | tax", Subjects(doc), "a keyword of the document information:");
        doc = WithSubjects("", ["report", "tax"], ("Subject", "Report"), ("Keywords", "tax"));
        doc.Info.Subject = null;
        doc.Info.Keywords = "report";
        Equal("report | report", Subjects(doc), "a new keyword:");
        doc = WithSubjects("<pdf:Keywords>report, tax</pdf:Keywords>", ["Tax report", "tax"], ("Subject", "tax report"));
        doc.Info.Subject = null;
        Equal("tax", Subjects(doc), "no keyword is the whole subject:");
    }

    [Fact]
    public static void AnyNumberOfOldValuesIsLookedFor()
    {
        string[] many = Enumerable.Range(10, 40).Select(i => "ZQ" + i).ToArray();
        var doc = WithSubjects(string.Concat(many.Select(one => $"<pdf:Keywords>{one}</pdf:Keywords>")) + string.Concat(many.Select(one => $"<dc:description>{one} s</dc:description>")),
            [.. many, .. many.Select(one => one + " s"), "unrelated"]);
        doc.Info.Keywords = null;
        doc.Info.Subject = null;
        Equal("unrelated", Subjects(doc));
    }

    [Fact]
    public static void AnOldKeywordInAnAttributeOfASubjectGoes()
    {
        var doc = WithSubjects("", ["<rdf:li rdf:resource='ZQKEYA'/>", "unrelated"], ("Keywords", "ZQKEYA"));
        doc.Info.Keywords = null;
        True(!HasMark(doc.ToArray(), "ZQKEYA"), "the keyword is gone");
        Equal("unrelated", Subjects(doc));
    }

    [Fact]
    public static void TheDayOfACreationDateIsTheOneInItsOwnZone()
    {
        string packet = Wrapped($"<rdf:RDF {Namespaces}><rdf:Description><dc:date><rdf:Seq><rdf:li>1987-06-05</rdf:li><rdf:li>1987-06-06</rdf:li><rdf:li>1987-06-06T04:30:04Z</rdf:li><rdf:li>1987-06-06T04:30:05Z</rdf:li></rdf:Seq></dc:date></rdf:Description></rdf:RDF>");
        var doc = PdfDocument.Open(FileWith(Encoding.UTF8.GetBytes(packet), new[] { ("CreationDate", "D:19870605233002-05'00'") }));
        doc.Info.CreationDate = null;
        Equal("1987-06-06 | 1987-06-06T04:30:05Z", string.Join(" | ", Packet.Of(PdfDocument.Open(doc.ToArray())).All("dc:date/rdf:Seq/rdf:li").Cast<System.Xml.XmlNode>().Select(item => item.InnerText)));
    }

    [Theory]
    [InlineData("a second rdf:RDF", "<rdf:RDF {0}><rdf:Description><ex:a>1</ex:a></rdf:Description></rdf:RDF><rdf:RDF {0}><rdf:Description>{1}</rdf:Description></rdf:RDF>")]
    [InlineData("a node of another name", "<rdf:RDF {0}><ex:Document>{1}</ex:Document></rdf:RDF>")]
    [InlineData("a description in another", "<rdf:RDF {0}><rdf:Description><rdf:Description>{1}</rdf:Description></rdf:Description></rdf:RDF>")]
    public static void AnOldValueInAPlaceXmpDoesNotUseGoesToo(string where, string form)
    {
        string packet = Wrapped("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">" + string.Format(form, Namespaces,
            "<dc:creator><rdf:Seq><rdf:li>ZQAUT</rdf:li></rdf:Seq></dc:creator><dc:title>ZQTIT</dc:title><pdf:Keywords>ZQKEYA</pdf:Keywords><xmp:ModifyDate>1988-07-06T05:04:03Z</xmp:ModifyDate>") + "</x:xmpmeta>");
        byte[] file = FileWith(Encoding.UTF8.GetBytes(packet), Marked);
        foreach (bool clear in new[] { true, false })
        {
            var doc = PdfDocument.Open(file);
            foreach (string key in new[] { "Author", "Title", "Keywords" }) Change(doc, key, clear);
            byte[] saved = doc.ToArray();
            foreach (string mark in new[] { "ZQAUT", "ZQTIT", "ZQKEYA" }) True(!HasMark(saved, mark), $"{where}: {mark} is gone");
            Equal(0, doc.Warnings.Count, "warnings:");
            string text = Packet.Of(PdfDocument.Open(saved)).Text;
            Equal(!clear, text.Contains("New author") && text.Contains("New title"), where + ": the new values are there");
        }
        True(HasMark(PdfDocument.Open(file).ToArray(), "1988-07-06"), "a save that changes nothing leaves such a place alone");
    }

    [Theory]
    [InlineData("", "<ex:Picture rdf:about='uuid:7'>{0}</ex:Picture>")]
    [InlineData("", "<ex:Picture about='uuid:7'>{0}</ex:Picture>")]
    [InlineData("", "<rdf:Description rdf:about='uuid:7'><rdf:Description>{0}</rdf:Description></rdf:Description>")]
    [InlineData("", "<ex:Picture rdf:ID='p7'>{0}</ex:Picture>")]
    [InlineData("", "<ex:Picture rdf:nodeID='p7'>{0}</ex:Picture>")]
    [InlineData("", "<ex:Picture rdf:about='uuid:7'><rdf:Description>{0}</rdf:Description></ex:Picture>")]
    [InlineData("", "<rdf:Description><rdf:Description rdf:about='uuid:7'>{0}</rdf:Description></rdf:Description>")]
    [InlineData("", "<rdf:Description><ex:part><ex:Picture>{0}</ex:Picture></ex:part></rdf:Description>")]
    [InlineData("", "</rdf:RDF><rdf:RDF " + Namespaces + "><rdf:Description rdf:about='uuid:7'>{0}</rdf:Description>")]
    [InlineData("uuid:1", "<ex:Picture rdf:about='uuid:7'>{0}</ex:Picture>")]
    public static void WhatThePacketSaysOfAnotherResourceStays(string document, string other)
    {
        const string own = "<dc:title>Picture seven</dc:title><dc:creator>ZQAUT</dc:creator><pdf:Keywords>ZQKEYA</pdf:Keywords><dc:subject><rdf:Bag><rdf:li>ZQKEYA</rdf:li></rdf:Bag></dc:subject><dc:date>1987-06-05</dc:date><pdf:ModDate>1999-01-01</pdf:ModDate>";
        string packet = Wrapped($"<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF {Namespaces}><rdf:Description rdf:about='{document}'><ex:a>1</ex:a></rdf:Description>{string.Format(other, own)}</rdf:RDF></x:xmpmeta>");
        foreach (bool clear in new[] { true, false })
        {
            var doc = PdfDocument.Open(FileWith(Encoding.UTF8.GetBytes(packet), Marked));
            foreach (string key in Marks.Keys) Change(doc, key, clear);
            doc.Info.ModificationDate = Modified;
            string text = Packet.Of(PdfDocument.Open(doc.ToArray())).Text;
            Assert.Contains(own, text);
            Equal(!clear, text.Contains("New title"), "the document has its new title:");
        }
    }

    [Theory]
    [InlineData("", "<ex:Document rdf:about=''>{0}</ex:Document>")]
    [InlineData("uuid:1", "<ex:Document rdf:about='uuid:1'>{0}</ex:Document>")]
    [InlineData("uuid:1", "<ex:Document rdf:about=''>{0}</ex:Document>")]
    [InlineData("uuid:1", "<ex:Document about='uuid:1'><rdf:Description>{0}</rdf:Description></ex:Document>")]
    public static void AnotherPlaceAboutTheDocumentLosesTheOldValueAndGetsNoNewOne(string document, string other)
    {
        const string own = "<dc:title>ZQTIT</dc:title><pdf:Keywords>ZQKEYA</pdf:Keywords><dc:subject><rdf:Bag><rdf:li>ZQKEYA</rdf:li><rdf:li>unrelated</rdf:li></rdf:Bag></dc:subject>";
        string packet = Wrapped($"<rdf:RDF {Namespaces}><rdf:Description rdf:about='{document}'><ex:a>1</ex:a></rdf:Description>{string.Format(other, own)}</rdf:RDF>");
        var doc = PdfDocument.Open(FileWith(Encoding.UTF8.GetBytes(packet), Marked));
        Change(doc, "Title", clear: false);
        Change(doc, "Keywords", clear: false);
        string text = Packet.Of(PdfDocument.Open(doc.ToArray())).Text;
        Assert.Contains(string.Format(other, "<dc:subject><rdf:Bag><rdf:li>unrelated</rdf:li></rdf:Bag></dc:subject>"), text);
        True(text.IndexOf("New title", StringComparison.Ordinal) is > 0 and int at && at < text.IndexOf("<ex:Document", StringComparison.Ordinal), "the new title is in the document's own description");
    }

    [Fact]
    public static void KeywordsThatOnlyAnotherPlaceSaysTellWhichSubjectsGo()
    {
        const string own = "<dc:subject><rdf:Bag><rdf:li>ZQKEYA</rdf:li><rdf:li>unrelated</rdf:li></rdf:Bag></dc:subject>";
        string packet = Wrapped($"<rdf:RDF {Namespaces}><rdf:Description rdf:about=''>{own}</rdf:Description><ex:Document><pdf:Keywords>ZQKEYA</pdf:Keywords></ex:Document></rdf:RDF>");
        var doc = PdfDocument.Open(FileWith(Encoding.UTF8.GetBytes(packet), []));
        doc.Info.Keywords = null;
        Equal("unrelated", Subjects(doc), "subjects:");
    }

    [Fact]
    public static void ATextInPiecesIsFoundWhicheverOfThemHasIt()
    {
        foreach (string pieces in new[] { "ZQKEYA<!-- c --> ", " <!-- c -->ZQKEYA", "<![CDATA[ZQKEYA]]> " })
        {
            var doc = WithSubjects("", [$"<rdf:li>{pieces}</rdf:li>", "unrelated"], ("Keywords", "ZQKEYA"));
            doc.Info.Keywords = null;
            Equal("unrelated", Subjects(doc), pieces);
        }
    }

    [Fact]
    public static void AListOfManyIndentedItemsIsChangedInTimeThatGrowsWithIt()
    {
        string indent = "\n" + new string(' ', 50);
        string packet = Wrapped($"<rdf:RDF {Namespaces}><rdf:Description><dc:subject><rdf:Bag>{string.Concat(Enumerable.Repeat(indent + "<rdf:li>other</rdf:li>", 200_000))}</rdf:Bag></dc:subject><dc:title><rdf:Alt>{string.Concat(Enumerable.Repeat(indent + "<rdf:li>Old</rdf:li>", 200_000))}</rdf:Alt></dc:title></rdf:Description></rdf:RDF>");
        var doc = PdfDocument.Open(FileWith(Encoding.UTF8.GetBytes(packet), new[] { ("Keywords", "k"), ("Title", "Old") }));
        doc.Info.Keywords = null;
        doc.Info.Title = "New";
        var watch = System.Diagnostics.Stopwatch.StartNew();
        doc.ToArray();
        // It takes about a second. It took minutes when the text of the list was looked through for each piece of it.
        InTime(watch.Elapsed < TimeSpan.FromSeconds(15), $"400,000 items took {watch.Elapsed.TotalSeconds:F1} s");
    }

    [Fact]
    public static void AValueThatOnlyTheXmpHasGoesWhenItIsCleared()
    {
        byte[] file = FileWith(Encoding.UTF8.GetBytes(MarkedForms["elements"]), null);
        var doc = PdfDocument.Open(file);
        Equal(null, doc.Info.Author, "the author that the document information has:");
        doc.Info.Author = null;
        doc.Info.Keywords = null;
        doc.Info.CreationDate = null;
        byte[] saved = doc.ToArray();
        foreach (string mark in new[] { "ZQAUT", "ZQKEYA", "ZQKEYB", "ZQKEYC", "1987-06-05" }) True(!HasMark(saved, mark), mark + " is gone");
        True(HasMark(saved, "ZQTIT") && HasMark(saved, "ZQPRO"), "what was not cleared stays");
    }

    [Fact]
    public static void TheEarlyNameOfTheModificationDateGoesWhenThatDateIsGiven()
    {
        byte[] file = FileWith(Encoding.UTF8.GetBytes(MarkedForms["early names"]), Marked);
        True(HasMark(PdfDocument.Open(file).ToArray(), "1988-07-06"), "a save that changes nothing leaves it");
        foreach (DateTimeOffset? date in new DateTimeOffset?[] { null, Modified })
        {
            var doc = PdfDocument.Open(file);
            doc.Info.ModificationDate = date;
            True(!HasMark(doc.ToArray(), "1988-07-06"), "it is gone once the date is " + (date is null ? "cleared" : "set"));
        }
    }

    [Theory]
    [InlineData("elements")]
    [InlineData("attributes")]
    [InlineData("early names")]
    public static void WithoutAChangeThePacketKeepsItsBytes(string form)
    {
        foreach (var encoding in new[] { Encoding.UTF8, Encoding.BigEndianUnicode })
        {
            byte[] packet = encoding.GetBytes(MarkedForms[form]);
            var doc = PdfDocument.Open(FileWith(packet, Marked));
            doc.Reproducible = true;      // no time of saving, so not one byte may differ
            doc.Info.Title = doc.Info.Title;
            doc.Info.Keywords = "ZQKEYA, ZQKEYB; ZQKEYC two";
            Assert.Equal(packet, Packet.BytesOf(PdfDocument.Open(doc.ToArray())));
        }
    }

    [Fact]
    public static void XmpThatCannotBeReadStaysAndTheWarningNamesWhatItMayStillHave()
    {
        byte[] packet = Encoding.UTF8.GetBytes(MarkedForms["elements"].Replace("</rdf:RDF>", ""));
        var doc = PdfDocument.Open(FileWith(packet, Marked));
        doc.Info.Author = null;
        doc.Info.Keywords = "new";
        byte[] saved = doc.ToArray();
        True(Holds(saved, packet), "the packet is as it was");
        var warning = Assert.Single(doc.Warnings);
        Equal(PdfWarningKind.MetadataNotUpdated, warning.Kind);
        Assert.EndsWith(" What was changed or cleared there may still be in it as it was: Author, Keywords.", warning.Message);
        True(!warning.Message.Contains("ZQ"), "the message gives no value");

        doc = PdfDocument.Open(FileWith(packet, Marked));
        doc.ToArray();
        Assert.EndsWith("those in the document information.", Assert.Single(doc.Warnings).Message);

        // Also one that the document information did not have: the packet may.
        doc = PdfDocument.Open(FileWith(packet, null));
        doc.Info.Author = null;
        doc.ToArray();
        Assert.EndsWith(" as it was: Author.", Assert.Single(doc.Warnings).Message);
    }

    // ---- an XFA form -----------------------------------------------------------------------------------

    private const string Template = "<template xmlns=\"http://www.xfa.org/schema/xfa-template/2.8/\"><subform><desc><text name=\"title\">ZQTIT &amp; co</text><text name=\"creator\">ZQAUT</text></desc><draw>ZQPRO</draw></subform></template>";

    /// <summary>A file with a form of one field and an XFA form in parts, cut in the middle of an element.</summary>
    private static byte[] FileWithXfa(string xfa, bool withPacket = true, bool single = false)
    {
        byte[] all = Encoding.UTF8.GetBytes("<xdp:xdp xmlns:xdp=\"http://ns.adobe.com/xdp/\">" + xfa + "</xdp:xdp>");
        int cut = all.Length / 2;
        return RawPdf.Build("/Root 1 0 R /Info 5 0 R",
            $"<</Type /Catalog /Pages 2 0 R {(withPacket ? "/Metadata 8 0 R" : "")} /AcroForm <</Fields [4 0 R] /DR <</Font <</Helv 9 0 R>>>> /DA (/Helv 11 Tf 0 g) /XFA {(single ? "6 0 R" : "[(a) 6 0 R (b) 7 0 R]")}>>>>",
            "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources <<>> /Annots [4 0 R]>>",
            "<</Type /Annot /Subtype /Widget /FT /Tx /T (name) /F 4 /Rect [10 100 150 120] /P 3 0 R>>",
            "<<" + string.Join(" ", Marked.Select(entry => $"/{entry.Key} ({entry.Value})")) + ">>",
            RawPdf.Stream("", single ? all : all[..cut]), RawPdf.Stream("", all[cut..]),
            RawPdf.Stream("/Type /Metadata /Subtype /XML", Encoding.UTF8.GetBytes(MarkedForms["elements"])),
            "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>");
    }

    private const string InXfa = "The document information was changed, and the file has its form as an XFA form (/XFA) too, which NuxPdf does not change. ";

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    [InlineData(false, false, false)]
    public static void AnXfaFormStaysAndAWarningNamesTheOldValuesItHas(bool strict, bool withPacket, bool single)
    {
        string rdf = MarkedForms["elements"][(Wrapper.Length)..^Padding.Length];
        foreach (var (xfa, clear, names) in new[]
        {
            (Template, new[] { "Title", "Author", "Producer" }, "Title, Author"),     // the producer is only drawn there
            (Template, new[] { "Subject" }, null),
            (rdf, new[] { "Subject", "Keywords", "Creator", "CreationDate" }, "Subject, Keywords, Creator, CreationDate"),
            ("<desc><text>ZQKEYB</text></desc>", new[] { "Keywords" }, "Keywords"),   // one of several
            ("<desc><text><![CDATA[ZQTIT & co]]></text></desc>", new[] { "Title" }, "Title"),
            ("<desc><text name=\"created\">1987-06-05T04:03:04Z</text></desc>", new[] { "CreationDate" }, "CreationDate"),
            ("<config><creator>ZQCRE</creator></config>", new[] { "Creator" }, "Creator"),
            ("<x:y xmlns:x=\"y\"><RDF about=\"ZQAUT\"/></x:y>", new[] { "Author" }, "Author"),
            (Template, Array.Empty<string>(), null),
        })
        {
            var doc = PdfDocument.Open(FileWithXfa(xfa, withPacket, single), new PdfOpenOptions { Strict = strict });
            foreach (string key in clear) Change(doc, key, clear: true);
            byte[] saved = doc.ToArray();
            True(PdfDocument.Open(saved).Catalog.GetDict("AcroForm")!.ContainsKey("XFA"), "the XFA form is there");
            if (names is null) Equal(0, doc.Warnings.Count, "warnings:");
            else Equal(new PdfWarning(PdfWarningKind.MetadataNotUpdated, InXfa + "The XFA form describes itself with values that are still the old ones: " + names + ". A program that reads the XFA form finds them.", null, null), Assert.Single(doc.Warnings));
            doc.ToArray();
            Equal(names is null ? 0 : 1, doc.Warnings.Count, "warnings after a second save:");
        }
    }

    [Fact]
    public static void AnXfaFormThatCannotBeReadMayHaveAllThatWasChanged()
    {
        foreach (string damage in new[] { "<open>", "<a>\u0001</a>", "<!DOCTYPE a>", "&nbsp;", "\uFFFF" })
        foreach (bool strict in new[] { false, true })
        {
            var doc = PdfDocument.Open(FileWithXfa(damage + Template), new PdfOpenOptions { Strict = strict });
            Change(doc, "Author", clear: false);
            Change(doc, "Producer", clear: true);
            doc.ToArray();
            Equal(InXfa + "The XFA form could not be read, and may still have the old values: Author, Producer. A program that reads the XFA form finds them.", Assert.Single(doc.Warnings).Message);
        }
    }

    [Fact]
    public static void AnXfaFormThatIsTooLargeOrNestedTooDeepCountsAsOneThatCannotBeRead()
    {
        static bool Warned(byte[] file)
        {
            var doc = PdfDocument.Open(file);
            Change(doc, "Author", clear: true);
            doc.ToArray();
            return doc.Warnings.Any(warning => warning.Message.Contains("The XFA form could not be read, and may still have the old values: Author."));
        }
        // The outermost element is one more.
        static string Nested(int deep) => string.Concat(Enumerable.Repeat("<a>", deep)) + string.Concat(Enumerable.Repeat("</a>", deep));
        True(!Warned(FileWithXfa(Nested(99))), "100 deep is read");
        True(Warned(FileWithXfa(Nested(100))), "101 deep is not");

        // 64 MB is for all parts together: two of 40 MB are too much, and each by itself is not.
        static string Large(int megabytes) => new(' ', megabytes * 1024 * 1024);
        True(!Warned(FileWithXfa(Large(40))), "40 MB are read");
        True(Warned(FileWithXfa(Large(80))), "80 MB in two parts are not");
    }

    [Fact]
    public static void SeveralAuthorsAreFoundInAnXfaFormOneByOne()
    {
        var doc = PdfDocument.Open(FileWithXfa(Template));
        doc.Info.Author = "Ada; ZQAUT";
        doc = PdfDocument.Open(doc.ToArray());
        doc.Info.Author = null;
        doc.ToArray();
        Assert.EndsWith("still the old ones: Author. A program that reads the XFA form finds them.", Assert.Single(doc.Warnings).Message);
    }

    [Fact]
    public static void AnXfaFormThatWasTakenOutHasNoOldValues()
    {
        var doc = PdfDocument.Open(FileWithXfa(Template));
        doc.Form!["name"].SetValue("x");
        Change(doc, "Author", clear: true);
        byte[] saved = doc.ToArray();
        Equal(PdfWarningKind.XfaFormRemoved, Assert.Single(doc.Warnings).Kind);
        True(!HasMark(saved, "ZQAUT"), "the author is nowhere");
    }
}
