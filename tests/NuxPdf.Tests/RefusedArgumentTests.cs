using System.Reflection;
using NuxPdf;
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

    /// <summary>Each public place that takes a value of an enum: the property, or the method and its parameter; and what gives it a number.</summary>
    private static readonly Dictionary<string, (string Parameter, Action<int> Give)> Enums = new()
    {
        ["ImageBlock.Alignment"] = ("value", n => new ImageBlock(PdfImage.FromFile(Asset("logo.png"))).Alignment = (TextAlignment)n),
        ["Paragraph.Alignment"] = ("value", n => new Paragraph().Alignment = (TextAlignment)n),
        ["ParagraphStyle.Alignment"] = ("value", n => new Document().Styles.Add("Own").Alignment = (TextAlignment)n),
        ["TableColumn.Alignment"] = ("value", n => new TableColumn().Alignment = (TextAlignment)n),
        ["TableCell.Alignment"] = ("value", n => new TableCell().Alignment = (TextAlignment)n),
        ["TableCell.VerticalAlignment"] = ("value", n => new TableCell().VerticalAlignment = (VerticalAlignment)n),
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
        ["PdfGraphics.DrawText(alignment)"] = ("alignment", n => Page().Graphics.DrawText("a", Font, PdfColor.Black, new PdfRect(0, 0, 90, 90), (TextAlignment)n)),
        ["PdfGraphics.DrawText(verticalAlignment)"] = ("verticalAlignment", n => Page().Graphics.DrawText("a", Font, PdfColor.Black, new PdfRect(0, 0, 90, 90), TextAlignment.Left, (VerticalAlignment)n)),
        ["PdfGraphics.BeginArtifact(kind)"] = ("kind", n => Page().Graphics.BeginArtifact((PdfArtifactKind)n)),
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
        doc.AddPage().Dictionary["Own"] = new PdfArray(1e300, -1e300, 3.403e38, 1e17, double.NaN);
        var read = PdfDocument.Open(doc.ToArray(), new PdfOpenOptions { Strict = true });
        var own = read.Pages[0].Dictionary.GetArray("Own")!;
        True(own.Number(0) > 3.402e38 && own.Number(1) < -3.402e38, "written as the largest there is");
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

    private static byte[] SaveOpen(PdfDocument doc) { doc.CompressObjects = false; return doc.ToArray(); }

    private static byte[] FontWithMap(int platform, int encoding, params int[] map)
    {
        var table = new List<byte> { 0, 0, 0, 1 };
        void Two(int number) { table.Add((byte)(number >> 8)); table.Add((byte)number); }
        Two(platform); Two(encoding); Two(0); Two(12);
        foreach (int number in map) Two(number);
        return HostileFiles.WithTable(File.ReadAllBytes(Ttf), "cmap", table.ToArray());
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
