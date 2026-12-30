using System.Collections.ObjectModel;
using System.Reflection;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// The lists of a layout document are given out as <see cref="Collection{T}"/>, so that one that checks what goes into
/// it can take their place later. The library itself reads the list behind each, so this costs a layout nothing.
/// </summary>
public static class PublicListTests
{
    private const BindingFlags Own = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    /// <summary>Whether a type is wanted, or has a wanted one inside it: in an array, a Nullable, a Func or a list of lists.</summary>
    private static bool Holds(Type type, Func<Type, bool> wanted) =>
        wanted(type) || type.HasElementType && Holds(type.GetElementType()!, wanted) || type.IsGenericType && type.GetGenericArguments().Any(inside => Holds(inside, wanted));

    private static bool Is(Type type, Type generic) => type.IsGenericType && type.GetGenericTypeDefinition() == generic;

    /// <summary>The members that a program can see, protected ones too, that give or take a wanted type.</summary>
    private static string Members(Func<Type, bool> wanted, bool onlyGiven = false)
    {
        static bool Seen(MethodBase? method) => method is not null && (method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly);
        bool Taken(MethodBase method) => !onlyGiven && method.GetParameters().Any(parameter => Holds(parameter.ParameterType, wanted));
        return string.Join(", ", typeof(PdfDocument).Assembly.GetExportedTypes().SelectMany(type => type.GetMembers(Own)).Where(member => member switch
        {
            PropertyInfo property => (Seen(property.GetMethod) || Seen(property.SetMethod)) && Holds(property.PropertyType, wanted),
            FieldInfo field => (field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly) && Holds(field.FieldType, wanted),
            MethodInfo { IsSpecialName: false } method => Seen(method) && (!onlyGiven && Holds(method.ReturnType, wanted) || Taken(method)),
            ConstructorInfo made => Seen(made) && Taken(made),
            _ => false,
        }).Select(member => $"{member.DeclaringType!.Name}.{member.Name}").Distinct().Order(StringComparer.Ordinal));
    }

    [Fact]
    public static void NoPublicMemberGivesOrTakesAList()
    {
        // The low-level objects can change in any version, and an array of a PDF is used by the library everywhere.
        Equal("PdfArray.Items", Members(type => Is(type, typeof(List<>))), "members that are a List<T> or hold one;");
        Equal("PdfDictionary.Entries", Members(type => Is(type, typeof(Dictionary<,>))), "members that are a Dictionary or hold one;");
        // PdfPen.DashPattern gives a copy each time. The bytes of a PdfString are its own.
        Equal("PdfPen.DashPattern, PdfString.Bytes", Members(type => type.IsArray, onlyGiven: true), "properties that are an array or hold one;");
        Equal("BlockContainer.Blocks, Document.Hyphenation, Document.Sections, DropDown.Options, Paragraph.TabStops, ParagraphStyle.TabStops, PdfOutline.Items, PdfOutlineItem.Children, SideBySide.Boxes, Table.Columns, Table.Rows, TableRow.CarriedValues, TableRow.Cells",
            Members(type => Is(type, typeof(Collection<>))), "members that are a Collection<T> or hold one;");
    }

    [Fact]
    public static void TheSearchForListsLooksInsideOtherTypes()
    {
        bool List(Type type) => Holds(type, one => Is(one, typeof(List<>)));
        True(List(typeof(List<int>)) && List(typeof(List<int>[])) && List(typeof(Func<int, List<int>>)) && List(typeof(IReadOnlyList<IReadOnlyList<List<int>>>)), "a list is found wherever it is");
        True(!List(typeof(IReadOnlyList<int>)) && !List(typeof(int[])), "and nothing else is one");
    }

    private static Document Example(out Section section, out Table table, out Paragraph paragraph)
    {
        var doc = new Document { Tagged = false };
        section = doc.AddSection();
        section.Header.AddParagraph("Header");
        section.AddParagraph("First");
        paragraph = section.AddParagraph("A\tB");
        paragraph.TabStops.Add(new TabStop(100));
        table = section.AddTable();
        table.AddColumn(100);
        table.AddColumn(100);
        table.AddRow("a", "b");
        table.AddRow("c", "d");
        // What a contents list, a style and a table in a cell make the layout walk.
        section.AddHeading("Heading");
        section.AddTableOfContents();
        doc.Styles.Add("Label").SpaceAfter = 9;
        section.AddParagraph("Styled", "Label");
        var outer = section.AddTable();
        outer.AddColumn(200);
        var nested = outer.AddRow()[0].AddTable();
        nested.AddColumn(90);
        // One deeper again.
        var deepest = nested.AddRow()[0].AddTable();
        deepest.AddColumn(60);
        deepest.AddRow("inside");
        section.AddTextFrame(300, 300, 100).Content.AddParagraph("Frame");
        return doc;
    }

    /// <summary>The texts of the first page in the order they are drawn. The dots of a contents list are written as two.</summary>
    private static string Drawn(Document doc) => string.Join("|", PageContent.Of(RoundTrip(doc.Render()).Pages[0]).Texts.Select(text => text.Value.Length > 1 && text.Value.All(c => c == '.') ? ".." : text.Value));

    [Fact]
    public static void WhatAProgramChangesInAListIsWhatIsLaidOut()
    {
        var doc = Example(out var section, out var table, out var paragraph);
        Equal("Header|First|A|B|a|b|c|d|Heading|Heading|..|1|Styled|inside|Frame", Drawn(doc), "as it was made;");

        // Each list is one object, over what the Add methods put there before it was first asked for.
        True(ReferenceEquals(section.Blocks, section.Blocks) && ReferenceEquals(table.Rows, table.Rows) && ReferenceEquals(table.Columns, table.Columns) && ReferenceEquals(doc.Sections, doc.Sections)
            && ReferenceEquals(table.Rows[0].Cells, table.Rows[0].Cells) && ReferenceEquals(paragraph.TabStops, paragraph.TabStops), "asked again, a list is the same object");
        Equal("8 2 2 1 2 1", $"{section.Blocks.Count} {table.Rows.Count} {table.Columns.Count} {doc.Sections.Count} {table.Rows[0].Cells.Count} {paragraph.TabStops.Count}", "counts;");

        // Out of the lists, into them, and in another order.
        section.Blocks.RemoveAt(0);
        (table.Rows[0], table.Rows[1]) = (table.Rows[1], table.Rows[0]);
        table.Rows[1].Cells.RemoveAt(0);
        table.Rows.Insert(1, new TableRow { Cells = { new TableCell(), new TableCell() } });
        table.Rows[1][1].AddParagraph("new");
        Equal("Header|A|B|c|d|new|b|Heading|Heading|..|1|Styled|inside|Frame", Drawn(doc), "after the changes;");
        // And what the Add methods add afterwards is in the list that was given out.
        var rows = table.Rows;
        var added = table.AddRow("e", "f");
        True(rows.Count == 4 && rows[3] == added && rows[^1].Cells[1] == added[1], "a row added afterwards is in the list");

        // Reverse is a method of LINQ here: it gives a new sequence, as the guide says.
        rows.Reverse();
        True(rows[3] == added, "Reverse leaves the list as it is");

        // A column that is put in place of another in the list that was asked for is the one that is laid out.
        double Of(string text) => PageContent.Of(RoundTrip(doc.Render()).Pages[0]).Texts.Single(found => found.Value == text).X;
        double before = Of("d");
        var columns = table.Columns;
        columns[0] = new TableColumn { Width = 150 };
        Near(before + 50, Of("d"), "the second column begins after the new first one:");
        var third = table.AddColumn(40);
        True(columns.Count == 3 && columns[2] == third, "a column added afterwards is in the list");

        paragraph.TabStops[0] = new TabStop(200);
        Near(72 + 200, PageContent.Of(RoundTrip(doc.Render()).Pages[0]).Texts.Single(text => text.Value == "B").X, "the tab goes to the new stop:");
        var second = doc.AddSection();
        doc.Sections.Remove(second);
        doc.Sections.Clear();
        Equal(0, doc.Sections.Count, "sections after Clear;");
    }

    [Fact]
    public static void TheTabStopsOfAStyleAreOneList()
    {
        var doc = new Document();
        var style = doc.Styles.Add("Label");
        style.TabStops.Add(new TabStop(150));
        True(ReferenceEquals(style.TabStops, style.TabStops) && style.TabStops.Count == 1, "asked again, the list is the same object");
        doc.AddSection().AddParagraph("A\tB", "Label");
        Near(72 + 150, PageContent.Of(RoundTrip(doc.Render()).Pages[0]).Texts.Single(text => text.Value == "B").X, "the stop of the style:");
        style.ClearTabStops();
        Equal(0, style.TabStops.Count, "stops after ClearTabStops;");
    }

    [Fact]
    public static void ClearTabStopsEmptiesTheListOfTheParagraph()
    {
        var doc = new Document();
        var paragraph = doc.AddSection().AddParagraph("A\tB");
        double Tab() => PageContent.Of(RoundTrip(doc.Render()).Pages[0]).Texts.Single(text => text.Value == "B").X;
        double without = Tab();
        var stops = paragraph.TabStops;
        stops.Add(new TabStop(150));
        Near(72 + 150, Tab(), "the stop of the paragraph:");
        paragraph.ClearTabStops();
        True(stops.Count == 0 && ReferenceEquals(stops, paragraph.TabStops), "the list that was asked for is empty");
        Near(without, Tab(), "without a stop:");
        stops.Add(new TabStop(170));
        Near(72 + 170, Tab(), "a stop added afterwards:");
    }

    /// <summary>The collections that were made in a document so far, by class and field: each is made when it is first asked for.</summary>
    private static string Made(Document doc)
    {
        var made = new List<string>();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        void Look(object of, Type type, string field)
        {
            var info = type.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic) ?? throw new InvalidOperationException($"{type.Name} has no field {field}.");
            if (info.GetValue(of) is not null) made.Add($"{type.Name}.{field}");
        }
        void Walk(BlockContainer container)
        {
            if (!seen.Add(container)) return;
            Look(container, typeof(BlockContainer), "_blocks");
            foreach (var block in container.BlockList)
                if (block is Paragraph) Look(block, typeof(Paragraph), "_tabStops");
                else if (block is TextFrame frame) Walk(frame.Content);
                else if (block is Table table)
                {
                    Look(table, typeof(Table), "_rows");
                    Look(table, typeof(Table), "_columns");
                    foreach (var row in table.RowList)
                    {
                        Look(row, typeof(TableRow), "_cells");
                        foreach (var cell in row.CellList) Walk(cell);
                    }
                }
        }
        Look(doc, typeof(Document), "_sections");
        foreach (var section in doc.SectionList) { Walk(section); Walk(section.Header); Walk(section.Footer); }
        foreach (var style in doc.Styles.Added) Look(style, typeof(ParagraphStyle), "_tabStopsShown");
        return string.Join(", ", made);
    }

    /// <summary>
    /// A Collection is an object more for each table, row, cell and paragraph, and foreach over one makes another. The
    /// library reads the lists behind them, so none is there that the program did not ask for.
    /// </summary>
    [Fact]
    public static void ALayoutDoesNotGoThroughTheCollections()
    {
        var doc = Example(out var section, out var table, out _);
        // The example adds a stop to one paragraph, and asks for its list with that.
        Equal("Paragraph._tabStops", Made(doc), "made by building the document;");
        doc.Render();
        Equal("Paragraph._tabStops", Made(doc), "made by Render;");
        doc.ToRtf();
        Equal("Paragraph._tabStops", Made(doc), "made by ToRtf;");
        _ = (doc.Sections, section.Blocks, table.Rows, table.Columns, table.Rows[0].Cells, doc.Styles["Label"].TabStops);
        Equal("Document._sections, BlockContainer._blocks, Paragraph._tabStops, Table._rows, Table._columns, TableRow._cells, ParagraphStyle._tabStopsShown", Made(doc), "control: made by asking;");
    }

    [Fact]
    public static void NeitherAWarningNorARefusalGoesThroughTheCollections()
    {
        // Too wide a table, a header without room for the text and a cell without a column.
        var warned = new Document();
        var section = warned.AddSection();
        for (int i = 0; i < 80; i++) section.Header.AddParagraph("Header");
        var wide = section.AddTable();
        wide.AddColumn(900);
        wide.AddColumn();
        wide.AddRow("a", "b");
        // On the second page the header is known to leave no room, and is laid out block by block.
        section.AddPageBreak();
        section.AddParagraph("second page");
        warned.Render();
        Equal("HeaderOrFooterTooTall, TableMadeNarrower", string.Join(", ", warned.Warnings.Select(warning => warning.Kind).Distinct().Select(kind => kind.ToString()).Order(StringComparer.Ordinal)), "the warnings;");
        Equal("", Made(warned), "made for the warnings;");

        var itself = new Document();
        var table = itself.AddSection().AddTable();
        table.AddColumn(100);
        table.AddRow()[0].Add(table);
        Assert.Throws<InvalidOperationException>(() => itself.Render());
        Assert.Throws<InvalidOperationException>(() => itself.ToRtf());
        Equal("", Made(itself), "made for the refusal of a table in itself;");
    }

    /// <summary>Two threads that ask for a list for the first time get the same object, whichever of them made it.</summary>
    [Fact]
    public static void ThreadsThatFirstAskTogetherGetTheSameList()
    {
        const int rounds = 400;
        var different = new int[7];
        Barrier start = null!, together = null!, done = null!;
        Document doc = null!;
        var got = new object[2][];
        void Ask(int thread)
        {
            var section = doc.SectionList[0];
            var paragraph = (Paragraph)section.BlockList[0];
            var table = (Table)section.BlockList[1];
            var row = table.RowList[0];
            var style = doc.Styles.Added.Single();
            got[thread] = new object[7];
            // Together before each list, so that both ask at the same time.
            for (int list = 0; list < 7; list++)
            {
                together.SignalAndWait();
                got[thread][list] = list switch { 0 => doc.Sections, 1 => section.Blocks, 2 => table.Rows, 3 => table.Columns, 4 => row.Cells, 5 => paragraph.TabStops, _ => style.TabStops };
            }
        }
        void Run(int thread)
        {
            for (int round = 0; round < rounds; round++)
            {
                start.SignalAndWait();
                Ask(thread);
                done.SignalAndWait();
            }
        }
        var other = new Thread(() => Run(1)) { IsBackground = true };
        void New()
        {
            doc = new Document();
            var section = doc.AddSection();
            section.AddParagraph("text");
            var table = section.AddTable();
            table.AddColumn(100);
            table.AddRow("a");
            doc.Styles.Add("Label");
        }
        void Compare() { for (int list = 0; list < 7; list++) if (!ReferenceEquals(got[0][list], got[1][list])) different[list]++; }
        start = new Barrier(2, _ => New());
        together = new Barrier(2);
        done = new Barrier(2, _ => Compare());
        other.Start();
        Run(0);
        other.Join();
        Equal("0 0 0 0 0 0 0", string.Join(' ', different), $"times in {rounds} that the threads got different lists: Sections, Blocks, Rows, Columns, Cells, TabStops of a paragraph and of a style;");
    }
}
