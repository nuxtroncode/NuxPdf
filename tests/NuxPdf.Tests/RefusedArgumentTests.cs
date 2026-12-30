using System.Reflection;
using NuxPdf;
using NuxPdf.Fonts;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// What a program can never mean is refused where it is given, by the name of the caller's own parameter
/// (NUXPDF-218). What is read from a file is not held to it. Numbers are in <see cref="GivenNumberTests"/>.
/// </summary>
public static class RefusedArgumentTests
{
    private static readonly PdfFont Font = new(PdfFontFace.Helvetica, 10);
    private static readonly string Ttf = Asset("DejaVuSans.ttf");
    private static PdfPage Page() => new PdfDocument().AddPage();
    private static Section Body() => new Document().AddSection();

    /// <summary>A value that this kind of barcode can hold.</summary>
    private static string ValueFor(int type) => type switch { (int)BarcodeType.Ean13 => "4006381333931", (int)BarcodeType.UpcA => "036000291452", _ => "a" };

    /// <summary>Each public place that takes a value of an enum: the property, or the method and its parameter; and what gives it a number.</summary>
    private static readonly Dictionary<string, (string Parameter, Action<int> Give)> Enums = new()
    {
        ["ImageBlock.Alignment"] = ("value", n => new ImageBlock(PdfImage.FromFile(Asset("logo.png"))).Alignment = (TextAlignment)n),
        ["DataMatrixBlock.Alignment"] = ("value", n => new DataMatrixBlock("a").Alignment = (TextAlignment)n),
        ["QrCodeBlock.Alignment"] = ("value", n => new QrCodeBlock("a").Alignment = (TextAlignment)n),
        ["QrCodeBlock.ErrorCorrection"] = ("value", n => new QrCodeBlock("a").ErrorCorrection = (QrErrorCorrection)n),
        ["QrCodeBlock(errorCorrection)"] = ("errorCorrection", n => _ = new QrCodeBlock("a", (QrErrorCorrection)n)),
        ["BlockContainer.AddQrCode(errorCorrection)"] = ("errorCorrection", n => Body().AddQrCode("a", errorCorrection: (QrErrorCorrection)n)),
        ["TextFrame.AddQrCode(errorCorrection)"] = ("errorCorrection", n => new TextFrame().AddQrCode("a", errorCorrection: (QrErrorCorrection)n)),
        ["PdfGraphics.DrawQrCode(errorCorrection)"] = ("errorCorrection", n => Page().Graphics.DrawQrCode("a", 0, 0, 90, (QrErrorCorrection)n)),
        ["Chart.Alignment"] = ("value", n => Chart.Bar(null, new[] { 1 }, i => i).Alignment = (TextAlignment)n),
        ["BarcodeBlock.Alignment"] = ("value", n => new BarcodeBlock("a").Alignment = (TextAlignment)n),
        ["BarcodeBlock(type)"] = ("type", n => _ = new BarcodeBlock(ValueFor(n), (BarcodeType)n)),
        ["BlockContainer.AddBarcode(type)"] = ("type", n => Body().AddBarcode(ValueFor(n), (BarcodeType)n)),
        ["TextFrame.AddBarcode(type)"] = ("type", n => new TextFrame().AddBarcode(ValueFor(n), (BarcodeType)n)),
        ["PdfGraphics.DrawBarcode(type)"] = ("type", n => Page().Graphics.DrawBarcode(ValueFor(n), (BarcodeType)n, 0, 0, 90, 50)),
        ["Paragraph.Alignment"] = ("value", n => new Paragraph().Alignment = (TextAlignment)n),
        ["ParagraphStyle.Alignment"] = ("value", n => new Document().Styles.Add("Own").Alignment = (TextAlignment)n),
        ["TableColumn.Alignment"] = ("value", n => new TableColumn().Alignment = (TextAlignment)n),
        ["TableCell.Alignment"] = ("value", n => new TableCell().Alignment = (TextAlignment)n),
        ["Box.VerticalAlignment"] = ("value", n => new SideBySide().AddBox().VerticalAlignment = (VerticalAlignment)n),
        ["TableCell.VerticalAlignment"] = ("value", n => new TableCell().VerticalAlignment = (VerticalAlignment)n),
        ["TextField.Alignment"] = ("value", n => new TextField("a").Alignment = (TextAlignment)n),
        ["TextFrame.HorizontalReference"] = ("value", n => new TextFrame().HorizontalReference = (FrameReference)n),
        ["TextFrame.VerticalReference"] = ("value", n => new TextFrame().VerticalReference = (FrameReference)n),
        ["TabStop.Alignment"] = ("Alignment", n => _ = new TabStop(5) with { Alignment = (TabAlignment)n }),
        ["TabStop.Leader"] = ("Leader", n => _ = new TabStop(5) with { Leader = (TabLeader)n }),
        ["TabStop(Alignment)"] = ("Alignment", n => _ = new TabStop(5, (TabAlignment)n)),
        ["TabStop(Leader)"] = ("Leader", n => _ = new TabStop(5, TabAlignment.Left, (TabLeader)n)),
        ["TabStop.RightEdge(leader)"] = ("leader", n => TabStop.RightEdge((TabLeader)n)),
        ["Table.AddColumn(alignment)"] = ("alignment", n => new Table().AddColumn(null, (TextAlignment)n)),
        ["Table`1.AddColumn(alignment)"] = ("alignment", n =>
        {
            var table = new Table<string>(System.Globalization.CultureInfo.InvariantCulture);
            Exception? first = Record.Exception(() => table.AddColumn("a", s => s, null, null, (TextAlignment)n));
            Exception? second = Record.Exception(() => table.AddColumn("a", (cell, s) => cell.AddParagraph(s), null, (TextAlignment)n));
            Equal(first?.Message, second?.Message, "both ways to add a column");
            if (first is not null) throw first;
        }),
        ["PdfDocument.AttachFile(relationship)"] = ("relationship", n => new PdfDocument().AttachFile("a", [], relationship: (PdfAttachmentRelationship)n)),
        ["PdfDocument.AttachInvoice(profile)"] = ("profile", n => new PdfDocument().AttachInvoice(InvoiceTests.Xml("urn:example:own"), (InvoiceProfile)n)),
        ["PdfDocument.PdfA"] = ("value", n => new PdfDocument().PdfA = (PdfALevel)n),
        ["PdfDocument.PdfUA"] = ("value", n => new PdfDocument().PdfUA = (PdfUALevel)n),
        ["Document.PdfUA"] = ("value", n => new Document().PdfUA = (PdfUALevel)n),
        ["Document.PdfA"] = ("value", n => new Document().PdfA = (PdfALevel)n),
        ["PdfGraphics.DrawText(alignment)"] = ("alignment", n => Page().Graphics.DrawText("a", Font, PdfColor.Black, new PdfRect(0, 0, 90, 90), (TextAlignment)n)),
        ["PdfGraphics.DrawText(verticalAlignment)"] = ("verticalAlignment", n => Page().Graphics.DrawText("a", Font, PdfColor.Black, new PdfRect(0, 0, 90, 90), TextAlignment.Left, (VerticalAlignment)n)),
        ["PdfGraphics.BeginArtifact(kind)"] = ("kind", n => Page().Graphics.BeginArtifact((PdfArtifactKind)n)),
        ["PdfComment(kind)"] = ("kind", n => _ = new PdfComment((PdfCommentKind)(n == 0 ? 2 : n), "a")),   // 0 is Other, which is read and not made
        ["PdfComment.Reply(status)"] = ("status", n => Page().AddComment(new PdfRect(0, 0, 9, 9), new PdfComment(PdfCommentKind.Note, "a")).Reply("a", null, (PdfCommentStatus)n)),
        ["PdfPage.CreateGraphics(layer)"] = ("layer", n => Page().CreateGraphics((PdfContentLayer)n)),
    };

    public static TheoryData<string> EnumNames => new(Enums.Keys);

    [Theory]
    [MemberData(nameof(EnumNames))]
    public static void AValueThatAnEnumDoesNotHaveIsRefused(string name)
    {
        var (parameter, give) = Enums[name];
        foreach (int number in new[] { 99, -1, int.MaxValue })
        {
            var refused = Assert.Throws<ArgumentOutOfRangeException>(() => give(number));
            Equal(parameter, refused.ParamName, "the parameter");
            True(refused.Message.Contains($" is {number}, which is not one of the values of ", StringComparison.Ordinal), refused.Message);
        }
        give(0);
        give(1);
    }

    /// <summary>A new place that takes an enum has to be in the table above.</summary>
    [Fact]
    public static void EveryPublicPlaceForAnEnumIsLookedAt()
    {
        static bool IsEnum(Type type) => (Nullable.GetUnderlyingType(type) ?? type).IsEnum;
        const BindingFlags all = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var type in typeof(PdfDocument).Assembly.GetExportedTypes().Where(type => !type.IsEnum && !typeof(Delegate).IsAssignableFrom(type)))
        {
            foreach (var property in type.GetProperties(all))
                if (IsEnum(property.PropertyType) && property.SetMethod is { IsPublic: true }) found.Add($"{type.Name}.{property.Name}");
            foreach (var method in type.GetMethods(all).Where(method => !method.IsSpecialName && method.Name != "Deconstruct"))
                foreach (var one in method.GetParameters()) if (IsEnum(one.ParameterType)) found.Add($"{type.Name}.{method.Name}({one.Name})");
            foreach (var made in type.GetConstructors())
                foreach (var one in made.GetParameters()) if (IsEnum(one.ParameterType)) found.Add($"{type.Name}({one.Name})");
        }
        // Permissions are flags that are added together, and a file has bits of its own there: any are taken.
        found.RemoveWhere(name => name.EndsWith("(permissions)", StringComparison.Ordinal));
        Equal(string.Join("\n", Enums.Keys.Order(StringComparer.Ordinal)), string.Join("\n", found));
    }

    [Fact]
    public static void AnyBitsOfPermissionsAreTaken()
    {
        var doc = new PdfDocument();
        doc.AddPage();
        doc.Security.Encrypt("", "owner", (PdfPermissions)(-1));
        Equal(1, PdfDocument.Open(doc.ToArray()).Pages.Count);
    }

    /// <summary>What is null, empty or no width, and the parameter that has to be named.</summary>
    private static readonly Dictionary<string, (string Parameter, Action Give)> Named = new()
    {
        ["PdfName"] = ("value", () => _ = new PdfName(null!)),
        ["PdfString"] = ("bytes", () => _ = new PdfString((byte[])null!)),
        ["PdfArray of null"] = ("items", () => _ = new PdfArray((IEnumerable<PdfObject>)null!)),
        ["PdfArray with a null"] = ("items", () => _ = new PdfArray([PdfNull.Instance, null!])),
        ["PdfArray.Add"] = ("item", () => new PdfArray().Add(null!)),
        ["PdfDictionary of null"] = ("copyFrom", () => _ = new PdfDictionary(null!)),
        ["PdfDictionary.Set"] = ("name", () => new PdfDictionary().Set("Type", (string)null!)),
        ["PdfStructureElement.AddChild"] = ("type", () => new PdfDocument().Structure.Root.AddChild(null!)),
        ["Section.Add"] = ("block", () => Body().Add<Paragraph>(null!)),
        ["TableCell.Add"] = ("block", () => new TableCell().Add<Paragraph>(null!)),
        ["AddParagraph, style"] = ("style", () => Body().AddParagraph("a", "")),
        ["TextFrame.AddParagraph, style"] = ("style", () => new TextFrame().AddParagraph("a", " ")),
        ["Table.AddColumn, width"] = ("width", () => new Table().AddColumn(-1)),
        ["Table<T>.AddColumn, width"] = ("width", () => new Table<string>(System.Globalization.CultureInfo.InvariantCulture).AddColumn("a", s => s, width: -1)),
        ["Table<T>.AddColumn that draws, width"] = ("width", () => new Table<string>(System.Globalization.CultureInfo.InvariantCulture).AddColumn("a", (cell, s) => cell.AddParagraph(s), 3e9)),
        ["Table<T>.AddRow"] = ("item", () => new Table<string>(System.Globalization.CultureInfo.InvariantCulture).AddRow((string)null!)),
        ["Table<T>.AddRows"] = ("items", () => { var table = new Table<string>(System.Globalization.CultureInfo.InvariantCulture); table.AddColumn("a", s => s); table.AddRows(["a", null!]); }),
        ["GetFace"] = ("family", () => new PdfFontCollection().GetFace(null!)),
        ["GetFont"] = ("family", () => new PdfFontCollection().GetFont(null!, 9)),
        ["GetFamily"] = ("name", () => new PdfFontCollection().GetFamily(null!)),
        ["FromFiles, regular"] = ("regular", () => PdfFontFamily.FromFiles(null!)),
        ["FromFiles, bold"] = ("bold", () => PdfFontFamily.FromFiles(Ttf, bold: "")),
        ["FromFiles, italic"] = ("italic", () => PdfFontFamily.FromFiles(Ttf, italic: "")),
        ["FromFiles, boldItalic"] = ("boldItalic", () => PdfFontFamily.FromFiles(Ttf, boldItalic: "a\0b")),
    };

    public static TheoryData<string> NamedPlaces => new(Named.Keys);

    [Theory]
    [MemberData(nameof(NamedPlaces))]
    public static void AnErrorNamesTheParameterOfTheCaller(string name) => Equal(Named[name].Parameter, Assert.ThrowsAny<ArgumentException>(Named[name].Give).ParamName);

    [Fact]
    public static void WhatIsRefusedIsNotAdded()
    {
        var body = Body();
        Assert.ThrowsAny<ArgumentException>(() => body.AddParagraph("a", ""));
        Assert.ThrowsAny<ArgumentException>(() => body.Add<Paragraph>(null!));
        Equal(0, body.Blocks.Count);
        var table = new Table();
        Assert.ThrowsAny<ArgumentException>(() => table.AddColumn(20, (TextAlignment)9));
        Equal(0, table.Columns.Count);
    }

    /// <summary>The lists of an array and a dictionary take a null without a word. Saving says where it is.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void SavingSaysWhereANullIs(bool compress)
    {
        PdfDocument Made(Action<PdfDictionary> change)
        {
            var doc = new PdfDocument { CompressObjects = compress };
            change(doc.AddPage().Dictionary);
            return doc;
        }
        string Refused(Action<PdfDictionary> change)
        {
            var doc = Made(change);
            string message = Assert.Throws<InvalidOperationException>(() => doc.ToArray()).Message;
            True(message.EndsWith(" is null, so the document is not saved. Take it out. For the null of a PDF, give PdfNull.Instance.", StringComparison.Ordinal), message);
            return message;
        }
        True(Refused(page => page.Entries["Own"] = null!).StartsWith("The entry /Own in an object of the type /Page is", StringComparison.Ordinal), "an entry");
        True(Refused(page => { var list = new PdfArray([PdfNull.Instance]); list.Items.Add(null!); page["Own"] = list; }).StartsWith("Object 2 of an array in an object of the type /Page is", StringComparison.Ordinal), "an array");
        True(Refused(page => { var list = new PdfArray([PdfStream.Create([], false)]); list.Items.Add(null!); page["Contents"] = list; }).Contains("Object 2 of an array"), "the content");
        // Also where the page is drawn on, which reads that content, and in the fields of a form that is asked for them.
        var drawn = Made(page => { });
        drawn.Pages[0].Graphics.DrawString("a", Font, PdfColor.Black, 9, 9);
        drawn = PdfDocument.Open(drawn.ToArray());
        var both = new PdfArray([drawn.Pages[0].Dictionary["Contents"]!]);
        both.Items.Add(null!);
        drawn.Pages[0].Dictionary["Contents"] = both;
        drawn.Pages[0].Graphics.DrawString("b", Font, PdfColor.Black, 9, 9);
        True(Assert.Throws<InvalidOperationException>(() => drawn.ToArray()).Message.Contains(" of an array in an object of the type /Page is null"), "the content that was drawn over");
        // And among the links of a page with tags.
        var tagged = new Document { Tagged = true };
        tagged.AddSection().AddParagraph("a").AddLink("b", "https://example.com");
        var linked = tagged.Render();
        linked.Pages[0].Dictionary.GetArray("Annots")!.Items.Add(null!);
        True(Assert.Throws<InvalidOperationException>(() => linked.ToArray()).Message.StartsWith("Object 2 of an array in ", StringComparison.Ordinal), "the links");
        var form = PdfDocument.Open(File.ReadAllBytes(Asset("form.pdf")));
        form.Catalog.GetDict("AcroForm")!.GetArray("Fields")!.Items.Insert(0, null!);
        True(form.Form!.Fields.Count > 0, "the other fields are there");
        True(Assert.Throws<InvalidOperationException>(() => form.ToArray()).Message.StartsWith("Object 1 of an array in ", StringComparison.Ordinal), "the fields of a form");
        // As before: a null of a PDF, a reference to nothing, and null for an entry that goes.
        Made(page => { page["A"] = new PdfArray([PdfNull.Instance, new PdfRef(null!)]); page["Type"] = new PdfName("Page"); page["B"] = null; }).ToArray();
    }

    [Fact]
    public static void ANumberThatNoPdfCanHoldIsWrittenAsTheLargest()
    {
        var doc = new PdfDocument();
        doc.AddPage().Dictionary["Own"] = new PdfArray(1e300, -1e300, 3.4029e38, 1e17, double.NaN);
        var read = PdfDocument.Open(doc.ToArray(), new PdfOpenOptions { Strict = true });
        var own = read.Pages[0].Dictionary.GetArray("Own")!;
        True(own.Number(0) > 3.402e38 && own.Number(1) < -3.402e38, "written as the largest there is");
        Equal(3.4029e38, own.Number(2), "one that is read as it is");
        Equal(1e17, own.Number(3));
        Equal(0.0, own.Number(4));
    }

    /// <summary>What a file has is taken as it is, whatever a program would be told of it.</summary>
    [Fact]
    public static void OddValuesOfAFileAreReadChangedAndSaved()
    {
        var made = new PdfDocument();
        var page = made.AddPage();
        made.Outline.Add("far", page, 100);
        page.AddLink(new PdfRect(1, 2, 3, 4), page, 100);
        string file = System.Text.Encoding.Latin1.GetString(SaveOpen(made));
        string far = "9" + new string('0', 60);
        int at = file.IndexOf("/XYZ", StringComparison.Ordinal);
        True(at > 0, "a destination is there");
        file = System.Text.RegularExpressions.Regex.Replace(file, @"/XYZ (\S+) [0-9.]+ ", "/XYZ $1 " + far + " ").Replace("/Border", "/Zz /TextAlignment /Border");
        var doc = PdfDocument.Open(System.Text.Encoding.Latin1.GetBytes(file));
        var bookmark = doc.Outline.Items[0];
        double top = bookmark.Top;
        True(Math.Abs(top) > 1e38, $"the place is as far off as the file says: {top}");
        bookmark.Top = top;
        bookmark.Title = "changed";
        doc.Pages[0].Graphics.DrawString("a", Font, PdfColor.Black, 9, 9);
        var again = PdfDocument.Open(doc.ToArray());
        Equal("changed", again.Outline.Items[0].Title);
        again.Outline.Items[0].Top = again.Outline.Items[0].Top;
        var joined = PdfDocument.Merge(again, PdfDocument.Open(SaveOpen(made)));
        Equal(2, PdfDocument.Open(joined.ToArray()).Pages.Count);
    }

    /// <summary>What the library reads from a file and hands out can be handed back, however odd the file is; a number like 1e300 is in no file.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public static void WhatIsReadFromAFileCanBeGivenBack(int turn)
    {
        var made = new PdfDocument();
        var first = made.AddPage();
        made.Outline.Add("far", first, 100);
        string text = System.Text.Encoding.Latin1.GetString(SaveOpen(made)), huge = "3" + new string('0', 38), beyond = "1" + new string('0', 39);
        byte[] File(string from, string to, string at) => System.Text.Encoding.Latin1.GetBytes(System.Text.RegularExpressions.Regex.Replace(
            System.Text.RegularExpressions.Regex.Replace(text, @"/MediaBox\s*\[[^\]]*\]", $"/Rotate {turn} /MediaBox [{from} {from} {to} {to}]"), @"/XYZ \S+ \S+ ", $"/XYZ {at} {at} "));
        foreach (var (from, to) in new[] { ("-" + huge, huge), ("-" + beyond, beyond) })
            foreach (string at in new[] { "-" + beyond, beyond })
            {
                var doc = PdfDocument.Open(File(from, to, at));
                var (page, bookmark) = (doc.Pages[0], doc.Outline.Items[0]);
                True(page.Height > 5e38 && Math.Max(Math.Abs(bookmark.Top), page.Height) > 5e38, "as odd as it was meant to be");
                bookmark.Top = bookmark.Top;
                doc.Outline.Add(bookmark.Title, bookmark.Page!, bookmark.Top);
                doc.Outline.Add("end", page, page.Height);
                bookmark.Children.Add(new PdfOutlineItem("beneath", page, -page.Height));
                page.AddLink(new PdfRect(0, 0, page.Width, page.Height), "https://example.com");
                page.AddLink(new PdfRect(0, 0, page.Width, page.Height), page, bookmark.Top);
                var other = new PdfDocument();
                other.Outline.Add(bookmark.Title, other.AddPage(), bookmark.Top);
                Assert.Throws<ArgumentOutOfRangeException>(() => doc.Outline.Add("own", page, 1e300));
                PdfDocument.Open(other.ToArray(), new PdfOpenOptions { Strict = true });
                // What is written is a number that a PDF can hold, and what is read of it can be given back again.
                var again = PdfDocument.Open(doc.ToArray(), new PdfOpenOptions { Strict = true });
                Equal(3, again.Outline.Items.Count);
                foreach (var item in again.Outline.Items.ToArray()) again.Outline.Add(item.Title, item.Page!, item.Top);
                var written = again.Pages[0].Dictionary.GetArray("Annots")!;
                Equal(2, written.Count);
                foreach (var link in written) foreach (var number in ((PdfDictionary)link.Resolve()).GetArray("Rect")!) True(Math.Abs(((PdfNumber)number).Value) <= 3.403e38, "a number of a PDF");
                PdfDocument.Merge(again, PdfDocument.Open(doc.ToArray())).ToArray();
            }
    }

    [Fact]
    public static void AnEntryThatIsNullReadsAsNone()
    {
        var dictionary = new PdfDictionary();
        dictionary.Entries["A"] = null!;
        True(dictionary.Get("A") is null && dictionary.GetArray("A") is null && dictionary.GetName("A") is null, "nothing is there");
    }

    private static byte[] SaveOpen(PdfDocument doc) { doc.CompressObjects = false; return doc.ToArray(); }

    private static byte[] FontWithMap(int platform, int encoding, params int[] map) => FontWithMaps((platform, encoding, map));

    /// <summary>The font with these character maps and no other, each given as numbers of two bytes.</summary>
    private static byte[] FontWithMaps(params (int Platform, int Encoding, int[] Map)[] maps)
    {
        var table = new List<byte>();
        void Two(int number) { table.Add((byte)(number >> 8)); table.Add((byte)number); }
        Two(0); Two(maps.Length);
        int at = 4 + 8 * maps.Length;
        foreach (var (platform, encoding, map) in maps)
        {
            Two(platform); Two(encoding); Two(0); Two(at);
            at += 2 * map.Length;
        }
        foreach (int number in maps.SelectMany(one => one.Map)) Two(number);
        return HostileFiles.WithTable(File.ReadAllBytes(Ttf), "cmap", table.ToArray());
    }

    /// <summary>A map in which the letter A has this glyph, and no other character has one.</summary>
    private static int[] MapOfA(int format, int glyph) => format switch
    {
        4 => [4, 32, 0, 4, 4, 1, 0, 'A', 0xFFFF, 0, 'A', 0xFFFF, (glyph - 'A') & 0xFFFF, 1, 0, 0],
        6 => [6, 12, 0, 'A', 1, glyph],
        _ => [12, 0, 0, 28, 0, 0, 0, 1, 0, 'A', 0, 'A', 0, glyph],
    };

    /// <summary>Every pair of a system and an encoding for Unicode is read in each of the formats 4, 6 and 12.</summary>
    [Fact]
    public static void EveryMapForUnicodeIsReadInTheThreeFormats()
    {
        foreach (var (platform, encoding) in new[] { (0, 0), (0, 1), (0, 2), (0, 3), (0, 4), (0, 6), (3, 1), (3, 10) })
            foreach (int format in new[] { 4, 6, 12 })
            {
                var bytes = FontWithMap(platform, encoding, MapOfA(format, 36));
                Equal(36, ((TrueTypeFontFace)PdfFontFace.FromBytes(bytes)).GlyphFor('A'), $"{platform}, {encoding}, {format}:");
                new PdfFontCollection().AddBytes(bytes);
            }
    }

    /// <summary>A font that was read before is read by the same map as before, wherever in the list the others are.</summary>
    [Theory]
    [InlineData(3, 1, 4, 3, 1, 6)]
    [InlineData(3, 10, 12, 3, 1, 6)]
    [InlineData(3, 0, 4, 0, 3, 6)]
    [InlineData(3, 0, 4, 0, 3, 12)]
    [InlineData(3, 1, 4, 3, 10, 4)]
    [InlineData(3, 1, 4, 0, 3, 12)]
    [InlineData(0, 3, 4, 3, 1, 12)]
    [InlineData(3, 1, 12, 3, 1, 6)]
    public static void TheBetterMapIsUsed(int platform, int encoding, int format, int otherPlatform, int otherEncoding, int otherFormat)
    {
        var (better, other) = ((platform, encoding, MapOfA(format, 36)), (otherPlatform, otherEncoding, MapOfA(otherFormat, 37)));
        Equal(36, ((TrueTypeFontFace)PdfFontFace.FromBytes(FontWithMaps(better, other))).GlyphFor('A'), "first");
        Equal(36, ((TrueTypeFontFace)PdfFontFace.FromBytes(FontWithMaps(other, better))).GlyphFor('A'), "last");
    }

    [Fact]
    public static void TheLastNumberOfARowIsNoCharacter()
    {
        var face = (TrueTypeFontFace)PdfFontFace.FromBytes(FontWithMap(3, 1, 6, 16, 0, 0xFFFD, 4, 36, 37, 38, 39));
        Equal(37, face.GlyphFor(0xFFFE));
        Equal(0, face.GlyphFor(0xFFFF));
        Equal(0, face.GlyphFor(0x10000));
    }

    /// <summary>The list of variants of characters (platform 0, encoding 5) is no character map, whatever its format says.</summary>
    [Theory]
    [InlineData(6)]
    [InlineData(12)]
    [InlineData(14)]
    public static void AListOfVariantsIsNoCharacterMap(int format)
    {
        var map = MapOfA(format == 14 ? 12 : format, 36);
        map[0] = format;
        Equal("Font has no Unicode character map.", Assert.Throws<PdfNotSupportedException>(() => PdfFontFace.FromBytes(FontWithMap(0, 5, map))).Message);
    }

    [Theory]
    [InlineData(3, 1)]
    [InlineData(0, 3)]
    public static void AFontWithOneRowOfCharactersIsRead(int platform, int encoding)
    {
        var whole = PdfFontFace.FromFile(Ttf);
        // The characters A, B, C and D: glyph 36, glyph 37, none, and one that the font does not have.
        var bytes = FontWithMap(platform, encoding, 6, 18, 0, 'A', 4, 36, 37, 0, 65535);
        var face = PdfFontFace.FromBytes(bytes);
        Equal(new PdfFont(whole, 10).MeasureWidth("AB"), new PdfFont(face, 10).MeasureWidth("AB"));
        new PdfFontCollection().AddBytes(bytes);
        var doc = new PdfDocument();
        doc.AddPage().Graphics.DrawString("ABBA", new PdfFont(face, 10), PdfColor.Black, 9, 9);
        Equal(1, PdfDocument.Open(doc.ToArray()).Pages.Count);
        // A character with a glyph that the font does not have is one without a glyph.
        Equal(new PdfFont(face, 10).MeasureWidth("C"), new PdfFont(face, 10).MeasureWidth("D"));
        // One that says it has more characters than bytes is damaged, and that is found when it is registered too.
        var damaged = FontWithMap(platform, encoding, 6, 18, 0, 'A', 40000, 36);
        Assert.Throws<PdfNotSupportedException>(() => PdfFontFace.FromBytes(damaged));
        Assert.Throws<PdfNotSupportedException>(() => new PdfFontCollection().AddBytes(damaged));
    }

    [Theory]
    [InlineData(3, 1, 2)]
    [InlineData(3, 10, 13)]
    [InlineData(0, 3, 10)]
    public static void AFontWithAnotherKindOfMapSaysWhichItHas(int platform, int encoding, int format)
    {
        var bytes = FontWithMap(platform, encoding, format, 6, 0, 0, 0, 0, 0, 0);
        string reason = $"The font's Unicode character map is of a kind that NuxPdf does not read: format {format} for platform {platform} and encoding {encoding}.";
        Equal(reason, Assert.Throws<PdfNotSupportedException>(() => PdfFontFace.FromBytes(bytes)).Message);
        True(Assert.Throws<PdfNotSupportedException>(() => new PdfFontCollection().AddBytes(bytes)).Message.Contains(reason), "and registered");
    }
}
