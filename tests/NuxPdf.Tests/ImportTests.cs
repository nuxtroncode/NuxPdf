using System.Text;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>What comes along with imported pages, and what stays behind.</summary>
public static class ImportTests
{
    private static readonly string[] Secrets =
    {
        "SECRET-VALUE", "SECRET-APPEARANCE", "SECRET-TOOLTIP", "SECRET-CAPTION", "SECRET-NESTED-VALUE",
        "SECRET-OPTION", "SECRET-STRAY", "SECRET page",
    };

    private static PdfString Text(string text) => PdfString.FromText(text);

    private static PdfArray Refs(params PdfRef[] items) => new(items.Cast<PdfObject>().ToArray());

    private static PdfRef Widget(PdfPage page, params (string Key, PdfObject Value)[] more)
    {
        var widget = new PdfDictionary
        {
            ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Widget"), ["P"] = page.Ref,
            ["Rect"] = new PdfArray(10, 10, 110, 30),
        };
        foreach (var (key, value) in more) widget[key] = value;
        return new PdfRef(widget);
    }

    private static PdfRef Group(string name, PdfArray kids, params (string Key, PdfObject Value)[] more)
    {
        var group = new PdfDictionary { ["T"] = Text(name), ["Kids"] = kids };
        foreach (var (key, value) in more) group[key] = value;
        var reference = new PdfRef(group);
        foreach (var kid in kids.Items) ((PdfDictionary)kid.Resolve())["Parent"] = reference;
        return reference;
    }

    private static PdfDictionary Appearance(string text) => new()
    {
        ["N"] = new PdfRef(PdfStream.Create(Encoding.Latin1.GetBytes("BT (" + text + ") Tj ET"), compress: false,
            new PdfDictionary { ["Type"] = new PdfName("XObject"), ["Subtype"] = new PdfName("Form"), ["BBox"] = new PdfArray(0, 0, 100, 20) })),
    };

    /// <summary>
    /// A two-page form put together by hand, since fields cannot be made through the library yet. Everything that
    /// must stay behind when only the first page is imported has SECRET in it, apart from a field that is not
    /// shown on any page, which has HIDDEN in it. The form does not list the field "stray", which a sound form would
    /// (<see cref="FieldTree"/>), unless <paramref name="sound"/> is set.
    /// </summary>
    private static PdfDocument TwoPageForm(bool sound = false)
    {
        var doc = new PdfDocument();
        var first = doc.AddPage();
        var second = doc.AddPage();
        var font = new PdfFont(PdfFontFace.Helvetica, 12);
        first.Graphics.DrawString("First page", font, PdfColor.Black, 50, 50);
        second.Graphics.DrawString("SECRET page", font, PdfColor.Black, 50, 50);
        var text = new PdfName("Tx");
        var button = new PdfName("Btn");

        // A field that is its own widget, on each page.
        var open = Widget(first, ("FT", text), ("T", Text("public")), ("V", Text("PUBLIC-VALUE")));
        var secret = Widget(second, ("FT", text), ("T", Text("SECRET-FIELD")), ("V", Text("SECRET-VALUE")), ("TU", Text("SECRET-TOOLTIP")), ("AP", Appearance("SECRET-APPEARANCE")));
        // One field shown on both pages.
        var sharedFirst = Widget(first);
        var sharedSecond = Widget(second, ("MK", new PdfDictionary { ["CA"] = Text("SECRET-CAPTION") }));
        var shared = Group("shared", Refs(sharedFirst, sharedSecond), ("FT", text), ("V", Text("on both")));
        // A field that only groups two others, one on each page.
        var nestedFirst = Widget(first, ("FT", text), ("T", Text("first")), ("V", Text("FIRST-VALUE")));
        var nestedSecond = Widget(second, ("FT", text), ("T", Text("SECRET-NESTED")), ("V", Text("SECRET-NESTED-VALUE")));
        var section = Group("section", Refs(nestedFirst, nestedSecond));
        // A field that is not shown anywhere.
        var hidden = new PdfRef(new PdfDictionary { ["FT"] = text, ["T"] = Text("HIDDEN-FIELD"), ["V"] = Text("HIDDEN-VALUE") });
        // A radio group with a button on each page and a value for each button.
        var radioFirst = Widget(first, ("AS", new PdfName("Off")));
        var radioSecond = Widget(second, ("AS", new PdfName("Off")));
        var radio = Group("choice", Refs(radioFirst, radioSecond), ("FT", button), ("Ff", new PdfNumber(1 << 15)),
            ("Opt", new PdfArray(new PdfObject[] { Text("Public option"), Text("SECRET-OPTION") })));
        // A field that the form does not list, shown on both pages.
        var strayFirst = Widget(first);
        var straySecond = Widget(second, ("TU", Text("SECRET-STRAY")));
        var stray = Group("stray", Refs(strayFirst, straySecond), ("FT", text));
        // A button on the first page that resets a field of the second and one shown on both.
        var reset = Widget(first, ("FT", button), ("Ff", new PdfNumber(1 << 16)), ("T", Text("reset")),
            ("A", new PdfDictionary { ["S"] = new PdfName("ResetForm"), ["Fields"] = Refs(secret, shared) }));

        first.Dictionary["Annots"] = Refs(open, sharedFirst, nestedFirst, radioFirst, strayFirst, reset);
        second.Dictionary["Annots"] = Refs(secret, sharedSecond, nestedSecond, radioSecond, straySecond);
        doc.Catalog["AcroForm"] = new PdfRef(new PdfDictionary
        {
            ["Fields"] = sound ? Refs(open, secret, shared, section, hidden, radio, reset, stray) : Refs(open, secret, shared, section, hidden, radio, reset),
            ["CO"] = Refs(secret),
            ["DA"] = new PdfString(Encoding.ASCII.GetBytes("/Helv 10 Tf 0 g")),
            ["DR"] = new PdfDictionary
            {
                ["Font"] = new PdfDictionary
                {
                    ["Helv"] = new PdfRef(new PdfDictionary { ["Type"] = new PdfName("Font"), ["Subtype"] = new PdfName("Type1"), ["BaseFont"] = new PdfName("Helvetica") }),
                },
            },
        });
        return doc;
    }

    /// <summary>
    /// The document as it comes back from being saved, for pages of a source whose form is faulty on purpose: it
    /// shows widgets that its list of fields does not reach. The copy has the same fault, so it is not kept for the
    /// check of saved files that <see cref="TestOutput"/> serves.
    /// </summary>
    private static PdfDocument OfAFaultySource(PdfDocument doc) => PdfDocument.Open(doc.ToArray(), new PdfOpenOptions { Strict = true });

    private static string Names(PdfDocument doc) => string.Join(", ", doc.Form?.Fields.Select(field => field.Name) ?? []);

    private static PdfDictionary FieldAtTop(PdfDocument doc, string name) =>
        doc.Catalog.GetDict("AcroForm")!.GetArray("Fields")!.Items.Select(item => (PdfDictionary)item.Resolve()).Single(field => field.GetText("T") == name);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void APageBringsOnlyTheFieldsThatAreShownOnIt(bool opened)
    {
        var whole = PageTests.Reachable(TwoPageForm().ToArray()).Text;
        foreach (string secret in Secrets) True(whole.Contains(secret), "control: the source holds " + secret);

        var source = PageTests.NewOrOpened(TwoPageForm(), opened);
        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);
        Equal("public, shared, section.first, choice, reset", Names(target), "the form can be used before the document is saved");

        string file = PageTests.SavedInTheClear(target);
        var bytes = Encoding.Latin1.GetBytes(file);
        var (pageObjects, text) = PageTests.Reachable(bytes);
        Assert.DoesNotContain("SECRET", file);
        Assert.DoesNotContain("SECRET", text);
        Assert.DoesNotContain("HIDDEN", text);
        Equal(1, pageObjects);

        var back = PdfDocument.Open(bytes);
        Equal("public, shared, section.first, choice, reset", Names(back));
        Equal("PUBLIC-VALUE", back.Form!["public"].Value);
        Equal("FIRST-VALUE", back.Form["section.first"].Value);
        Equal("on both", back.Form["shared"].Value);
        var page = back.Pages[0].Dictionary;
        var annotations = page.GetArray("Annots")!.Items.Select(item => (PdfDictionary)item.Resolve()).ToList();
        Equal(6, annotations.Count);
        True(annotations.TrueForAll(annotation => ReferenceEquals(annotation.Get("P"), page)), "every widget names the page it is on");

        var shared = FieldAtTop(back, "shared");
        Equal(1, shared.GetArray("Kids")!.Count, "the field shown on both pages keeps the widget on the page that came");
        True(ReferenceEquals(annotations[1].Get("Parent"), shared), "and that widget names it");

        var choice = FieldAtTop(back, "choice");
        Equal(1, choice.GetArray("Kids")!.Count);
        Equal("Public option", string.Join("|", choice.GetArray("Opt")!.Items.Select(item => ((PdfString)item.Resolve()).ToText())),
            "the button that came keeps its own value");

        var stray = (PdfDictionary)annotations[4].Get("Parent")!;
        Equal("stray", stray.GetText("T"));
        Equal(1, stray.GetArray("Kids")!.Count, "a field the form does not list is cut down as well");

        var resets = annotations[5].GetDict("A")!.GetArray("Fields")!;
        True(resets.Items[0].Resolve() is PdfNull, "the reset button no longer names the field that stayed behind");
        True(ReferenceEquals(resets.Items[1].Resolve(), shared), "and still names the one that came");
        var form = back.Catalog.GetDict("AcroForm")!;
        True(!form.ContainsKey("CO"), "the calculation order is not copied");
        True(form.GetDict("DR")?.GetDict("Font")?.ContainsKey("Helv") == true, "the fonts the fields name came along");
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    public static void PagesImportedInSeveralCallsBringTheirFieldsInTheOrderOfTheSource(bool opened, int order)
    {
        var source = PageTests.NewOrOpened(TwoPageForm(), opened);
        var target = new PdfDocument();
        switch (order)
        {
            case 0: target.ImportPages(source); break;
            case 1: target.ImportPages(source, 0, 1); target.ImportPages(source, 1, 1); break;
            default:
                target.ImportPages(source, 1, 1);
                Equal("SECRET-FIELD, shared, section.SECRET-NESTED, choice", Names(target), "after the second page alone");
                target.ImportPages(source, 0, 1);
                break;
        }
        const string all = "public, SECRET-FIELD, shared, section.first, section.SECRET-NESTED, HIDDEN-FIELD, choice, reset";
        Equal(all, Names(target));

        byte[] bytes = target.ToArray();
        var (pageObjects, text) = PageTests.Reachable(bytes);
        Equal(2, pageObjects);
        foreach (string secret in Secrets) True(text.Contains(secret), secret + " came along with its page");
        True(text.Contains("HIDDEN-VALUE"), "a field that is shown nowhere comes once every page has");

        var back = PdfDocument.Open(bytes);
        Equal(all, Names(back));
        var firstPage = back.Pages.Single(page => ContentOf(page).Contains("(First page)")).Dictionary;
        var shared = FieldAtTop(back, "shared");
        var kids = shared.GetArray("Kids")!.Items.Select(item => (PdfDictionary)item.Resolve()).ToList();
        Equal(2, kids.Count);
        True(ReferenceEquals(kids[0].Get("P"), firstPage) && !ReferenceEquals(kids[1].Get("P"), firstPage), "the widgets are in the order of the source");
        True(kids.TrueForAll(kid => ReferenceEquals(kid.Get("Parent"), shared)), "and each names the field");

        var choice = FieldAtTop(back, "choice");
        Equal("Public option|SECRET-OPTION", string.Join("|", choice.GetArray("Opt")!.Items.Select(item => ((PdfString)item.Resolve()).ToText())));
        True(ReferenceEquals(((PdfDictionary)choice.GetArray("Kids")!.Items[0].Resolve()).Get("P"), firstPage), "each button has the value it had");

        var reset = FieldAtTop(back, "reset");
        var resets = reset.GetDict("A")!.GetArray("Fields")!;
        True(ReferenceEquals(resets.Items[0].Resolve(), FieldAtTop(back, "SECRET-FIELD")) && ReferenceEquals(resets.Items[1].Resolve(), shared),
            "the reset button names the fields it named, whichever page came first");
        var stray = firstPage.GetArray("Annots")!.Items.Select(item => (PdfDictionary)item.Resolve()).Single(a => a.GetDict("Parent")?.GetText("T") == "stray").GetDict("Parent")!;
        Equal(2, stray.GetArray("Kids")!.Count);
    }

    [Fact]
    public static void ImportingTheSamePagesAgainBringsTheirFieldsAgainUnderNamesOfTheirOwn()
    {
        byte[] file = TwoPageForm().ToArray();
        var source = PdfDocument.Open(file);
        var target = new PdfDocument();
        target.ImportPages(source);
        string once = Names(target);
        target.ImportPages(source);
        string twice = once + ", public_2, SECRET-FIELD_2, shared_2, section_2.first, section_2.SECRET-NESTED, HIDDEN-FIELD_2, choice_2, reset_2";
        Equal(twice, Names(target));
        var back = OfAFaultySource(target);
        Equal(twice, Names(back));
        // The source's form does not list the field "stray", so its two widgets are reached on neither copy.
        Equal(4, FieldTree.Faults(back).Count(fault => fault.Contains("on page") && fault.Contains("is not reached")), "faults of the field tree:");
        Equal(4, FieldTree.Faults(back).Count);
        // One document imported twice gives the form that two documents opened from the same file give.
        Equal(twice, Names(PdfDocument.Merge(PdfDocument.Open(file), PdfDocument.Open(file))));
    }

    // ---- a page that is imported more than once ----

    private static List<PdfDictionary> AnnotationsOf(PdfPage page) =>
        page.Dictionary.GetArray("Annots")?.Items.Select(item => (PdfDictionary)item.Resolve()).ToList() ?? [];

    /// <summary>The number of the page that lists an annotation, which has to be one page only.</summary>
    private static int PageThatLists(PdfDocument doc, PdfDictionary annotation)
    {
        var pages = Enumerable.Range(0, doc.Pages.Count).Where(i => AnnotationsOf(doc.Pages[i]).Exists(listed => ReferenceEquals(listed, annotation))).ToList();
        Equal(1, pages.Count, "the number of pages that list an annotation:");
        return pages[0];
    }

    private static List<PdfDictionary> Kids(PdfDocument doc, string name) =>
        FieldAtTop(doc, name).GetArray("Kids")!.Items.Select(item => (PdfDictionary)item.Resolve()).ToList();

    /// <summary>What a widget draws when it is not being used.</summary>
    private static string Drawn(PdfDictionary widget) => Encoding.Latin1.GetString(((PdfStream)widget.GetDict("AP")!.Get("N")!).Decode());

    [Fact]
    public static void AFormMergedWithItselfHasTwoFieldsThatAreFilledInByThemselves()
    {
        var form = PdfDocument.Open(Asset("form.pdf"));
        var merged = PdfDocument.Merge(form, form);
        Equal("name, agree, color, name_2, agree_2, color_2", Names(merged));

        merged.Form!["name"].SetValue("First");
        merged.Form["name_2"].SetValue("Second");
        merged.Form["agree_2"].SetChecked(true);
        merged.Form["color"].SetValue("red");
        merged.Form["color_2"].SetValue("blue");
        var back = RoundTrip(merged);
        Equal(4, back.Pages.Count);
        Equal("First", back.Form!["name"].Value);
        Equal("Second", back.Form["name_2"].Value);
        True(back.Form["agree_2"].IsChecked && !back.Form["agree"].IsChecked, "one check box of the two is checked");
        Equal("red", back.Form["color"].Value);
        Equal("blue", back.Form["color_2"].Value);

        // Each field is on its own copy of the first page, and is drawn there with its own value.
        foreach (var (name, page) in new[] { ("name", 0), ("name_2", 2), ("agree", 0), ("agree_2", 2) })
        {
            var widget = FieldAtTop(back, name);
            Equal(page, PageThatLists(back, widget), name + " is on page");
            True(ReferenceEquals(widget.Get("P"), back.Pages[page].Dictionary), name + " names the page it is on");
        }
        True(Drawn(FieldAtTop(back, "name")).Contains("(First)") && !Drawn(FieldAtTop(back, "name")).Contains("Second"), "the first copy shows its own value");
        True(Drawn(FieldAtTop(back, "name_2")).Contains("(Second)") && !Drawn(FieldAtTop(back, "name_2")).Contains("First"), "and the second copy its own");
        Equal("Off", FieldAtTop(back, "agree").GetName("AS"));
        Equal("Yes", FieldAtTop(back, "agree_2").GetName("AS"));
        foreach (var (name, page, states) in new[] { ("color", 0, "red, Off"), ("color_2", 2, "Off, blue") })
        {
            var buttons = Kids(back, name);
            Equal(2, buttons.Count);
            True(buttons.TrueForAll(button => PageThatLists(back, button) == page && ReferenceEquals(button.Get("P"), back.Pages[page].Dictionary)), "the buttons of " + name + " are on its page");
            True(buttons.TrueForAll(button => ReferenceEquals(button.Get("Parent"), FieldAtTop(back, name))), "and belong to it");
            Equal(states, string.Join(", ", buttons.Select(button => button.GetName("AS"))));
        }
        Equal(8, back.Pages.SelectMany(AnnotationsOf).Distinct<PdfDictionary>(ReferenceEqualityComparer.Instance).Count(), "four widgets on each copy");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void APageImportedTwiceAndThenAThirdTimeHasAFieldOnEachCopy(bool opened)
    {
        var source = PageTests.NewOrOpened(OnePageForm("x"), opened);
        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);
        target.ImportPages(source, 0, 1);
        Equal("x, x_2", Names(target));
        target.Form!["x"].SetValue("One");
        target.Form["x_2"].SetValue("Two");
        var back = RoundTrip(target);
        Equal("One", back.Form!["x"].Value);
        Equal("Two", back.Form["x_2"].Value);

        // A third copy leaves the two that are there as they are, and has the value that the source has.
        target.ImportPages(source, 0, 1);
        Equal("x, x_2, x_3", Names(target));
        Equal("One", target.Form!["x"].Value);
        Equal("Two", target.Form["x_2"].Value);
        Equal("value of x", target.Form["x_3"].Value);
        target.Form["x_3"].SetValue("Three");
        back = RoundTrip(target);
        Equal(3, back.Pages.Count);
        string[] names = { "x", "x_2", "x_3" }, values = { "One", "Two", "Three" };
        for (int i = 0; i < 3; i++)
        {
            var field = FieldAtTop(back, names[i]);
            Equal(values[i], back.Form![names[i]].Value);
            Equal(i, PageThatLists(back, field), names[i] + " is on page");
            True(ReferenceEquals(field.Get("P"), back.Pages[i].Dictionary), names[i] + " names the page it is on");
            True(Drawn(field).Contains("(" + values[i] + ")"), names[i] + " shows its own value");
            Equal(1, AnnotationsOf(back.Pages[i]).Count);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void ALinkAndANoteOnAPageImportedTwiceBelongToOneCopyEach(bool opened)
    {
        var made = new PdfDocument();
        var page = made.AddPage();
        page.AddLink(new PdfRect(10, 10, 100, 20), "https://example.com/");
        // A note with the window that shows its text: each names the other, and both name their page.
        var note = new PdfRef(new PdfDictionary
        {
            ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Text"), ["P"] = page.Ref,
            ["Rect"] = new PdfArray(10, 40, 30, 60), ["Contents"] = Text("A note"),
        });
        var popup = new PdfRef(new PdfDictionary
        {
            ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Popup"), ["P"] = page.Ref,
            ["Rect"] = new PdfArray(40, 40, 140, 100), ["Parent"] = note,
        });
        ((PdfDictionary)note.Value)["Popup"] = popup;
        page.Dictionary.GetArray("Annots")!.Add(note);
        page.Dictionary.GetArray("Annots")!.Add(popup);
        var source = PageTests.NewOrOpened(made, opened);

        var target = new PdfDocument();
        target.ImportPages(source);
        target.ImportPages(source);
        byte[] saved = target.ToArray();
        var back = PdfDocument.Open(saved);
        Equal(2, back.Pages.Count);
        Equal(2, PageTests.Reachable(saved).PageObjects);
        var copies = back.Pages.Select(AnnotationsOf).ToList();
        for (int i = 0; i < 2; i++)
        {
            Equal("Link, Text, Popup", string.Join(", ", copies[i].Select(annotation => annotation.GetName("Subtype"))));
            foreach (var annotation in copies[i]) Equal(i, PageThatLists(back, annotation), annotation.GetName("Subtype") + " is on page");
            True(!copies[i][0].ContainsKey("P"), "control: the link does not name its page");
            True(ReferenceEquals(copies[i][1].Get("P"), back.Pages[i].Dictionary), "the note names the page it is on");
            True(ReferenceEquals(copies[i][2].Get("P"), back.Pages[i].Dictionary), "and so does its window");
            True(ReferenceEquals(copies[i][1].Get("Popup"), copies[i][2]) && ReferenceEquals(copies[i][2].Get("Parent"), copies[i][1]), "the note and its window name each other");
        }
        for (int i = 0; i < 3; i++) True(!ReferenceEquals(copies[0][i], copies[1][i]), "each copy has its own " + copies[0][i].GetName("Subtype"));

        // What is done to one copy is not done to the other.
        var first = AnnotationsOf(target.Pages[0]);
        first[1].SetText("Contents", "Changed on the first copy");
        target.Pages[0].Dictionary.GetArray("Annots")!.Items.RemoveAt(0);
        back = RoundTrip(target);
        Equal("Text, Popup", string.Join(", ", AnnotationsOf(back.Pages[0]).Select(annotation => annotation.GetName("Subtype"))));
        Equal("Link, Text, Popup", string.Join(", ", AnnotationsOf(back.Pages[1]).Select(annotation => annotation.GetName("Subtype"))));
        Equal("Changed on the first copy", AnnotationsOf(back.Pages[0])[0].GetText("Contents"));
        Equal("A note", AnnotationsOf(back.Pages[1])[1].GetText("Contents"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AReplyOnACopyOfAPageAnswersTheNoteOnThatCopy(bool opened)
    {
        var made = new PdfDocument();
        var page = made.AddPage();
        PdfRef Note(string text, PdfRef? answers = null)
        {
            var dict = new PdfDictionary
            {
                ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Text"), ["P"] = page.Ref,
                ["Rect"] = new PdfArray(10, 40, 30, 60), ["Contents"] = Text(text),
            };
            if (answers is not null)
            {
                dict["IRT"] = answers;
                dict["RT"] = new PdfName("R");
            }
            return new PdfRef(dict);
        }
        var note = Note("A note");
        var reply = Note("A reply", note);
        var second = Note("A reply to the reply", reply);
        // The reply is listed before the note that it answers.
        page.Dictionary["Annots"] = Refs(reply, note, second);
        var source = PageTests.NewOrOpened(made, opened);

        // Two copies by merging the document with itself, and a third by itself.
        var target = PdfDocument.Merge(source, source);
        target.ImportPages(source, 0, 1);
        var back = RoundTrip(target);
        Equal(3, back.Pages.Count);
        var copies = back.Pages.Select(AnnotationsOf).ToList();
        for (int i = 0; i < 3; i++)
        {
            Equal("A reply, A note, A reply to the reply", string.Join(", ", copies[i].Select(annotation => annotation.GetText("Contents"))));
            foreach (var annotation in copies[i]) Equal(i, PageThatLists(back, annotation), annotation.GetText("Contents") + " is on page");
            True(ReferenceEquals(copies[i][0].Get("IRT"), copies[i][1]), "the reply answers the note on its own copy of the page");
            True(ReferenceEquals(copies[i][2].Get("IRT"), copies[i][0]), "and the reply to it answers the reply on that copy");
            True(!copies[i][1].ContainsKey("IRT"), "control: the note answers nothing");
        }
        Equal(9, copies.SelectMany(copy => copy).Distinct<PdfDictionary>(ReferenceEqualityComparer.Instance).Count(), "three notes on each copy");
    }

    [Fact]
    public static void AnAnnotationAddedToOneCopyOfAPageIsNotOnTheOther()
    {
        // The page lists its annotations in an object of its own, and lists none.
        var made = new PdfDocument();
        made.AddPage().Dictionary["Annots"] = new PdfRef(new PdfArray());
        var source = PdfDocument.Open(made.ToArray());
        True(source.Pages[0].Dictionary["Annots"] is PdfRef, "control: the list is an object of its own");

        var target = new PdfDocument();
        target.ImportPages(source);
        target.ImportPages(source);
        target.Pages[1].AddLink(new PdfRect(10, 10, 100, 20), "https://example.com/");
        var back = RoundTrip(target);
        Equal(0, AnnotationsOf(back.Pages[0]).Count, "the first copy got no link");
        Equal(1, AnnotationsOf(back.Pages[1]).Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void CopiesOfAPageShareTheirContentFontsAndImages(bool opened)
    {
        var made = new PdfDocument();
        var page = made.AddPage();
        page.Graphics.DrawString("The quick brown fox jumps over the lazy dog, 0123456789 times.", new PdfFont(PdfFontFace.FromFile(Asset("DejaVuSans.ttf")), 12), PdfColor.Black, 50, 50);
        page.Graphics.DrawImage(PdfImage.FromFile(Asset("photo.jpg")), 50, 100, 200);
        var source = PageTests.NewOrOpened(made, opened);

        var once = new PdfDocument();
        once.ImportPages(source);
        var twice = new PdfDocument();
        twice.ImportPages(source);
        twice.ImportPages(source);
        var thrice = new PdfDocument();
        for (int i = 0; i < 3; i++) thrice.ImportPages(source, 0, 1);
        byte[] one = once.ToArray(), two = twice.ToArray(), three = thrice.ToArray();

        foreach (byte[] saved in new[] { two, three })
        {
            var back = PdfDocument.Open(saved);
            var first = back.Pages[0].Dictionary;
            foreach (var copy in back.Pages.Skip(1).Select(other => other.Dictionary))
            {
                True(!ReferenceEquals(first, copy), "each copy is a page of its own");
                foreach (string kind in new[] { "Font", "XObject" })
                {
                    var mine = first.GetDict("Resources")!.GetDict(kind)!.Entries;
                    var theirs = copy.GetDict("Resources")!.GetDict(kind)!.Entries;
                    Equal(1, mine.Count, "control: the page uses one " + kind);
                    True(mine.Keys.SequenceEqual(theirs.Keys) && ReferenceEquals(mine.Values.Single().Resolve(), theirs.Values.Single().Resolve()), "the copies use one " + kind);
                }
                var content = first.GetArray("Contents")!.Items.Select(item => item.Resolve()).ToList();
                True(content.Count > 0 && content.TrueForAll(part => part is PdfStream), "control: the page has content");
                True(content.SequenceEqual(copy.GetArray("Contents")!.Items.Select(item => item.Resolve()), ReferenceEqualityComparer.Instance), "the copies have the same content");
            }
        }
        // A page weighs what its font, its image and its content weigh. A copy adds the page itself and no more.
        True(one.Length > 6000, $"control: one copy weighs something, {one.Length} bytes");
        True(two.Length - one.Length < 600 && three.Length - two.Length < 600, $"a copy adds little: {one.Length}, {two.Length} and {three.Length} bytes for one, two and three copies");
        True(two.Length < one.Length * 5 / 4, $"two copies are far smaller than twice one copy: {two.Length} and {one.Length} bytes");
    }

    [Fact]
    public static void TheAppearanceOfAFieldIsOfEachCopyAndWhatItIsDrawnWithIsShared()
    {
        var form = PdfDocument.Open(Asset("form.pdf"));
        var back = RoundTrip(PdfDocument.Merge(form, form));
        PdfStream Normal(string name) => (PdfStream)FieldAtTop(back, name).GetDict("AP")!.Get("N")!;
        True(!ReferenceEquals(Normal("name"), Normal("name_2")), "each copy of the field has an appearance of its own");
        Equal(Encoding.Latin1.GetString(Normal("name").Decode()), Encoding.Latin1.GetString(Normal("name_2").Decode()), "which draws the same:");
        var font = Normal("name").Dictionary.GetDict("Resources")!.GetDict("Font")!.Get("Helv");
        True(font is PdfDictionary && ReferenceEquals(font, Normal("name_2").Dictionary.GetDict("Resources")!.GetDict("Font")!.Get("Helv")), "in the one font");

        // The two buttons of a radio group share their pictures in this file. The buttons of a copy still do,
        // and share none with the buttons of the other copy.
        PdfObject Off(string name, int button) => ((PdfDictionary)Kids(back, name)[button].GetDict("AP")!.Get("N")!).Get("Off")!;
        True(ReferenceEquals(Off("color", 0), Off("color", 1)) && ReferenceEquals(Off("color_2", 0), Off("color_2", 1)), "the buttons of a copy share their pictures as they did");
        True(!ReferenceEquals(Off("color", 0), Off("color_2", 0)), "the copies do not");
    }

    [Fact]
    public static void FlatteningAFormMergedWithItselfDrawsEachValueOnItsOwnPage()
    {
        var form = PdfDocument.Open(Asset("form.pdf"));
        var merged = PdfDocument.Merge(form, form);
        merged.Form!["name"].SetValue("First");
        merged.Form["name_2"].SetValue("Second");
        merged.Form.Flatten();
        var back = RoundTrip(merged);
        True(back.Form is null, "the form is gone");
        string DrawnOn(int page) => string.Join("\n", back.Pages[page].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values
            .Select(item => item.Resolve()).OfType<PdfStream>().Select(stream => Encoding.Latin1.GetString(stream.Decode())));
        True(DrawnOn(0).Contains("(First)") && !DrawnOn(0).Contains("(Second)"), "the first copy shows what its field held");
        True(DrawnOn(2).Contains("(Second)") && !DrawnOn(2).Contains("(First)"), "and the second copy what its own field held");
    }

    [Fact]
    public static void AnIndependentReaderFindsTheTextOfBothCopies()
    {
        // The text is in an embedded font, which both copies of the page use, and the document was never saved.
        const string text = "Imported twice: Ελληνικά, Кириллица.";
        var doc = new Document();
        doc.AddSection().AddParagraph(text);
        var other = new Document();
        other.AddSection().AddParagraph("Another document.");
        var rendered = doc.Render();
        byte[] merged = PdfDocument.Merge(rendered, other.Render(), rendered).ToArray();

        Assert.Contains(text, IndependentReader.TextOf(merged, page: 1));
        Assert.Contains("Another document.", IndependentReader.TextOf(merged, page: 2));
        Assert.Contains(text, IndependentReader.TextOf(merged, page: 3));
        Assert.DoesNotContain(text, IndependentReader.TextOf(merged, page: 2));
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    [InlineData(false, 3)]
    [InlineData(true, 3)]
    public static void TheSecondCopiesOfTheSourcesPagesAreToEachOtherWhatTheFirstCopiesAre(bool opened, int order)
    {
        var source = PageTests.NewOrOpened(TwoPageForm(), opened);
        var target = new PdfDocument();
        switch (order)
        {
            case 0: target.ImportPages(source); target.ImportPages(source); break;
            case 1: target.ImportPages(source); target.ImportPages(source, 0, 1); target.ImportPages(source, 1, 1); break;
            case 2: target.ImportPages(source); target.ImportPages(source, 1, 1); target.ImportPages(source, 0, 1); break;
            default:
                target.ImportPages(source, 0, 1);
                target.ImportPages(source, 0, 1);
                Equal("public, shared, section.first, choice, reset, public_2, shared_2, section_2.first, choice_2, reset_2", Names(target), "after the first page twice");
                target.ImportPages(source, 1, 1);
                target.ImportPages(source, 1, 1);
                break;
        }
        const string all = "public, SECRET-FIELD, shared, section.first, section.SECRET-NESTED, HIDDEN-FIELD, choice, reset";
        const string again = "public_2, SECRET-FIELD_2, shared_2, section_2.first, section_2.SECRET-NESTED, HIDDEN-FIELD_2, choice_2, reset_2";
        Equal(all + ", " + again, Names(target));

        byte[] bytes = target.ToArray();
        Equal(4, PageTests.Reachable(bytes).PageObjects);
        var back = PdfDocument.Open(bytes);
        Equal(all + ", " + again, Names(back));
        Equal(22, back.Pages.SelectMany(AnnotationsOf).Distinct<PdfDictionary>(ReferenceEqualityComparer.Instance).Count(), "six and five annotations on each copy");
        foreach (var annotation in back.Pages.SelectMany(AnnotationsOf))
            True(ReferenceEquals(annotation.Get("P"), back.Pages[PageThatLists(back, annotation)].Dictionary), "every widget names the page it is on");

        // The field shown on both pages is one field on the first copies and another on the second copies.
        var firstCopies = Kids(back, "shared").ConvertAll(widget => PageThatLists(back, widget));
        var secondCopies = Kids(back, "shared_2").ConvertAll(widget => PageThatLists(back, widget));
        Equal(2, firstCopies.Count);
        Equal(2, secondCopies.Count);
        True(!firstCopies.Intersect(secondCopies).Any(), "the two fields are on different pages");
        foreach (var copies in new[] { firstCopies, secondCopies })
            True(ContentOf(back.Pages[copies[0]]).Contains("(First page)") && ContentOf(back.Pages[copies[1]]).Contains("(SECRET page)"), "the widgets are in the order of the source");
        True(Kids(back, "shared_2").TrueForAll(widget => ReferenceEquals(widget.Get("Parent"), FieldAtTop(back, "shared_2"))), "and each names its own field");
        Equal("on both", back.Form!["shared_2"].Value);

        // What the fields of a copy name is of the same copy.
        foreach (string suffix in new[] { "", "_2" })
        {
            var resets = FieldAtTop(back, "reset" + suffix).GetDict("A")!.GetArray("Fields")!;
            True(ReferenceEquals(resets.Items[0].Resolve(), FieldAtTop(back, "SECRET-FIELD" + suffix)) && ReferenceEquals(resets.Items[1].Resolve(), FieldAtTop(back, "shared" + suffix)),
                "the reset button of a copy names the fields of that copy");
            var choice = FieldAtTop(back, "choice" + suffix);
            Equal("Public option|SECRET-OPTION", string.Join("|", choice.GetArray("Opt")!.Items.Select(item => ((PdfString)item.Resolve()).ToText())));
            Equal(2, choice.GetArray("Kids")!.Count);
            Equal("PUBLIC-VALUE", back.Form["public" + suffix].Value);
            Equal("SECRET-NESTED-VALUE", back.Form["section" + suffix + ".SECRET-NESTED"].Value);
        }
        var strays = back.Pages.SelectMany(AnnotationsOf).Select(annotation => annotation.GetDict("Parent")).Where(field => field?.GetText("T") == "stray")
            .Distinct<PdfDictionary?>(ReferenceEqualityComparer.Instance).ToList();
        Equal(2, strays.Count, "a field the form does not list comes once for each copy:");
        True(strays.TrueForAll(stray => stray!.GetArray("Kids")!.Count == 2), "with both its widgets");
    }

    [Fact]
    public static void ASecondCopyOfOnePageHasAFieldWithTheWidgetOfThatPageOnly()
    {
        var source = PdfDocument.Open(ThreePageForm().ToArray());
        var target = new PdfDocument();
        target.ImportPages(source);
        target.Form!["every"].SetValue("Set on the first copies");

        // The first page again. The field shown on every page comes a second time, with the one widget.
        target.ImportPages(source, 0, 1);
        Equal("own0, own1, every, own2, own0_2, every_2", Names(target));
        Equal("EVERY-VALUE", target.Form!["every_2"].Value, "the second field has the value of the source");
        Equal("Set on the first copies", target.Form["every"].Value, "and the first keeps its own");
        Equal("WIDGET-0, WIDGET-1, WIDGET-2", Tooltips(target, "every"));
        Equal("WIDGET-0", Tooltips(target, "every_2"));
        target.Form["every_2"].SetValue("Set on the second copies");
        string file = PageTests.SavedInTheClear(target);
        foreach (string once in new[] { "(WIDGET-1)", "(WIDGET-2)", "(OWN-VALUE-1)", "(OWN-VALUE-2)" })
            Equal(1, file.Split(once).Length - 1, "what is on the other pages only is not copied again: " + once);
        foreach (string again in new[] { "(WIDGET-0)", "(OWN-VALUE-0)" })
            Equal(2, file.Split(again).Length - 1, "control: what is on the first page is there twice: " + again);
        Equal(4, PageTests.Reachable(Encoding.Latin1.GetBytes(file)).PageObjects);

        // The third page a second time: its widget joins the second field, which keeps the value it was given.
        target.ImportPages(source, 2, 1);
        Equal("own0, own1, every, own2, own0_2, every_2, own2_2", Names(target));
        Equal("WIDGET-0, WIDGET-2", Tooltips(target, "every_2"));
        // And the second page: the widgets are in the order of the source, whatever order the pages came in.
        target.ImportPages(source, 1, 1);
        var back = RoundTrip(target);
        Equal("own0, own1, every, own2, own0_2, own1_2, every_2, own2_2", Names(back));
        Equal("WIDGET-0, WIDGET-1, WIDGET-2", Tooltips(back, "every"));
        Equal("WIDGET-0, WIDGET-1, WIDGET-2", Tooltips(back, "every_2"));
        Equal("Set on the first copies", back.Form!["every"].Value);
        Equal("Set on the second copies", back.Form["every_2"].Value);
        Equal("0, 1, 2", string.Join(", ", Kids(back, "every").Select(widget => PageThatLists(back, widget))));
        Equal("3, 5, 4", string.Join(", ", Kids(back, "every_2").Select(widget => PageThatLists(back, widget))));
        True(Kids(back, "every_2").TrueForAll(widget => ReferenceEquals(widget.Get("Parent"), FieldAtTop(back, "every_2"))), "each widget names the field of its copy");

        // A third copy of the first page starts a third field.
        target.ImportPages(source, 0, 1);
        Equal("own0, own1, every, own2, own0_2, own1_2, every_2, own2_2, own0_3, every_3", Names(target));
        Equal("WIDGET-0", Tooltips(target, "every_3"));
    }

    [Fact]
    public static void RemovingOneCopyOfAPageLeavesTheFieldsOfTheOther()
    {
        var form = PdfDocument.Open(Asset("form.pdf"));
        var merged = PdfDocument.Merge(form, form);
        merged.Form!["name"].SetValue("LEAVES-WITH-ITS-PAGE");
        merged.Form["name_2"].SetValue("Stays");
        merged.RemovePage(0);
        byte[] saved = merged.ToArray();
        Assert.DoesNotContain("LEAVES-WITH-ITS-PAGE", PageTests.Reachable(saved).Text);
        var back = PdfDocument.Open(saved);
        Equal("name_2, agree_2, color_2", Names(back));
        Equal("Stays", back.Form!["name_2"].Value);
        Equal(4, AnnotationsOf(back.Pages[1]).Count, "the copy that stays has its widgets");
        Equal(1, PageThatLists(back, FieldAtTop(back, "name_2")));
    }

    [Theory]
    // Whether the document was saved after the copy was removed. A field that went with a removed page gives
    // up its name when the document is saved, so the name is free again only then.
    [InlineData(false, "own0_3", "own0_2")]
    [InlineData(true, "own0_2", "own0_3")]
    public static void ACopyThatWasRemovedStillCountsWhenItsPageIsImportedAgain(bool savedBetween, string third, string fourth)
    {
        var source = PdfDocument.Open(ThreePageForm().ToArray());
        var target = new PdfDocument();
        target.ImportPages(source);
        target.ImportPages(source);
        target.Form!["every_2"].SetValue("Set on the second copies");
        // The second copy of the first page goes. The field shown on every page keeps its two other widgets.
        target.RemovePage(3);
        if (savedBetween) Equal("own0, own1, every, own2, own1_2, every_2, own2_2", Names(RoundTrip(target)));

        // The first page again. It is a third copy, not the second one anew: the field shown on every page
        // comes a third time, with the one widget, and does not join the field that the removed copy left on
        // the second copies of the other pages. Each field gets the first name that is free.
        target.ImportPages(source, 0, 1);
        const string stayed = "own0, own1, every, own2, own1_2, every_2, own2_2";
        var back = RoundTrip(target);
        Equal(stayed + ", " + third + ", every_3", Names(back));
        Equal(6, back.Pages.Count);
        Equal("WIDGET-1, WIDGET-2", Tooltips(back, "every_2"));
        Equal("4, 5", string.Join(", ", Kids(back, "every_2").Select(widget => PageThatLists(back, widget) + 1)), "the second field is on pages");
        Equal("WIDGET-0", Tooltips(back, "every_3"));
        Equal(6, PageThatLists(back, Kids(back, "every_3")[0]) + 1, "the third field is on page");
        Equal(6, PageThatLists(back, FieldAtTop(back, third)) + 1, "and so is the field that the first page has for itself, on page");
        Equal("Set on the second copies", back.Form!["every_2"].Value);
        Equal("EVERY-VALUE", back.Form["every_3"].Value, "the third field has the value of the source");

        // And once more: a fourth copy.
        target.ImportPages(source, 0, 1);
        back = RoundTrip(target);
        Equal(stayed + ", " + third + ", every_3, " + fourth + ", every_4", Names(back));
        Equal("WIDGET-0", Tooltips(back, "every_4"));
        Equal("WIDGET-1, WIDGET-2", Tooltips(back, "every_2"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void ALaterCopyOfAPageBringsOnlyWhatIsShownOnIt(bool opened)
    {
        var source = PageTests.NewOrOpened(TwoPageForm(), opened);
        var target = new PdfDocument();
        for (int copy = 0; copy < 3; copy++) target.ImportPages(source, 0, 1);
        Equal("public, shared, section.first, choice, reset, public_2, shared_2, section_2.first, choice_2, reset_2, public_3, shared_3, section_3.first, choice_3, reset_3", Names(target));

        string file = PageTests.SavedInTheClear(target);
        var bytes = Encoding.Latin1.GetBytes(file);
        var (pageObjects, text) = PageTests.Reachable(bytes);
        Assert.DoesNotContain("SECRET", file);
        Assert.DoesNotContain("SECRET", text);
        Assert.DoesNotContain("HIDDEN", text);
        Equal(3, pageObjects);
        var back = PdfDocument.Open(bytes);
        foreach (string suffix in new[] { "", "_2", "_3" })
        {
            Equal(1, Kids(back, "shared" + suffix).Count, "the field shown on both pages has the widget of the page that came");
            Equal("Public option", string.Join("|", FieldAtTop(back, "choice" + suffix).GetArray("Opt")!.Items.Select(item => ((PdfString)item.Resolve()).ToText())));
            var resets = FieldAtTop(back, "reset" + suffix).GetDict("A")!.GetArray("Fields")!;
            True(resets.Items[0].Resolve() is PdfNull && ReferenceEquals(resets.Items[1].Resolve(), FieldAtTop(back, "shared" + suffix)), "the reset button names the field of its own copy");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static async Task WhatAFileListsWhereItDoesNotBelongDoesNotComeWithALaterCopyEither(bool opened)
    {
        var made = new PdfDocument();
        var first = made.AddPage();
        var second = made.AddPage();
        second.Graphics.DrawString("SECRET page", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 50, 50);
        second.Flush();
        var text = new PdfName("Tx");
        var shown = Widget(first, ("FT", text), ("T", Text("shown")));
        // A note of the second page that says neither that it is an annotation nor where it is, and a link on
        // the first page that names it.
        var bare = new PdfRef(new PdfDictionary { ["Subtype"] = new PdfName("Text"), ["Contents"] = Text("SECRET-BARE-NOTE") });
        // The font that the first page is set in, listed as an annotation of the second.
        var font = new PdfRef(new PdfDictionary { ["Type"] = new PdfName("Font"), ["Subtype"] = new PdfName("Type1"), ["BaseFont"] = new PdfName("Helvetica") });
        first.Dictionary["Resources"] = new PdfDictionary { ["Font"] = new PdfDictionary { ["F1"] = font } };
        // A field that lists itself among its kids, and a chain of 150 fields, each with a widget on each page.
        var loopFirst = Widget(first);
        var loop = Group("loop", Refs(loopFirst, Widget(second, ("TU", Text("SECRET-LOOP")))), ("FT", text));
        ((PdfDictionary)loop.Value).GetArray("Kids")!.Add(loop);
        var deepFirst = Widget(first);
        var deepSecond = Widget(second, ("TU", Text("SECRET-DEEP")));
        var chain = Group("bottom", Refs(deepFirst, deepSecond), ("FT", text), ("V", Text("DEEP-VALUE")));
        for (int i = 0; i < 150; i++) chain = Group("level" + i, Refs(chain));
        // The second page itself, listed as an annotation of the first and as a field.
        first.Dictionary["Annots"] = Refs(shown, second.Ref, Link(first, bare), loopFirst, deepFirst);
        second.Dictionary["Annots"] = Refs(bare, font, (PdfRef)((PdfDictionary)loop.Value).GetArray("Kids")!.Items[1], deepSecond);
        made.Catalog["AcroForm"] = new PdfDictionary { ["Fields"] = Refs(shown, second.Ref, loop, chain) };
        var source = PageTests.NewOrOpened(made, opened);

        byte[] saved = await Task.Run(() =>
        {
            var target = new PdfDocument();
            for (int copy = 0; copy < 3; copy++) target.ImportPages(source, 0, 1);
            _ = target.Form?.Fields.Count;
            return target.ToArray();
        }, TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        var (pageObjects, reachable) = PageTests.Reachable(saved);
        Equal(3, pageObjects);
        Assert.DoesNotContain("SECRET", reachable);
        True(reachable.Contains("DEEP-VALUE"), "control: the field at the bottom of the chain came with its widget on the first page");
        var back = PdfDocument.Open(saved);
        var fonts = back.Pages.Select(page => page.Dictionary.GetDict("Resources")!.GetDict("Font")!.GetDict("F1")).ToList();
        Equal("Helvetica", fonts[0]!.GetName("BaseFont"));
        True(ReferenceEquals(fonts[0], fonts[1]) && ReferenceEquals(fonts[0], fonts[2]), "the copies share the font, although the second page lists it as an annotation");
    }

    [Fact]
    public static void AnAnnotationOfAnotherPageWaitsForTheCopyOfItsPageThatBelongsToTheSameCopy()
    {
        // A button on the first page hides a note on the second.
        var made = new PdfDocument();
        var first = made.AddPage();
        var second = made.AddPage();
        var note = new PdfRef(new PdfDictionary
        {
            ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("FreeText"), ["P"] = second.Ref,
            ["Rect"] = new PdfArray(10, 10, 110, 30), ["Contents"] = Text("SECRET-NOTE"),
        });
        // The action is an object of its own, as many files have it.
        var button = Widget(first, ("FT", new PdfName("Btn")), ("T", Text("toggle")), ("Ff", new PdfNumber(1 << 16)),
            ("A", new PdfRef(new PdfDictionary { ["S"] = new PdfName("Hide"), ["T"] = Refs(note) })));
        first.Dictionary["Annots"] = Refs(button);
        second.Dictionary["Annots"] = Refs(note);
        made.Catalog["AcroForm"] = new PdfDictionary { ["Fields"] = Refs(button) };
        var source = PdfDocument.Open(made.ToArray());

        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);
        target.ImportPages(source, 0, 1);
        Assert.DoesNotContain("SECRET", PageTests.Reachable(target.ToArray()).Text);

        // The second page once: its note is the one that the first copy of the button hides.
        target.ImportPages(source, 1, 1);
        string file = PageTests.SavedInTheClear(target);
        Equal(1, file.Split("(SECRET-NOTE)").Length - 1, "the note is there once:");
        PdfObject Hides(PdfDocument doc, string name) => FieldAtTop(doc, name).GetDict("A")!.GetArray("T")!.Items[0].Resolve();
        var back = PdfDocument.Open(Encoding.Latin1.GetBytes(file));
        True(ReferenceEquals(Hides(back, "toggle"), AnnotationsOf(back.Pages[2])[0]), "the first button names the note on the first copy of the second page");
        True(Hides(back, "toggle_2") is PdfNull, "the second button names no note yet");

        // And a second time: the second copy of the button finds the second copy of the note.
        target.ImportPages(source, 1, 1);
        back = RoundTrip(target);
        True(ReferenceEquals(Hides(back, "toggle"), AnnotationsOf(back.Pages[2])[0]), "the first button still names the first note");
        True(ReferenceEquals(Hides(back, "toggle_2"), AnnotationsOf(back.Pages[3])[0]), "and the second button the second");
    }

    [Fact]
    public static void DrawingOnOneCopyOfAPageDoesNotDrawOnTheOther()
    {
        // A page whose resources and whose list of content are objects of their own, which the copies share.
        var made = new PdfDocument();
        var page = made.AddPage();
        page.Graphics.DrawString("Original", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 50, 50);
        page.Flush();
        page.Dictionary["Resources"] = new PdfRef(page.Dictionary["Resources"]!);
        page.Dictionary["Contents"] = new PdfRef(page.Dictionary["Contents"]!);
        var source = PdfDocument.Open(made.ToArray());
        True(source.Pages[0].Dictionary["Resources"] is PdfRef && source.Pages[0].Dictionary["Contents"] is PdfRef, "control: both are objects of their own");

        var target = new PdfDocument();
        target.ImportPages(source);
        target.ImportPages(source);
        target.Pages[1].Graphics.DrawString("Stamped", new PdfFont(PdfFontFace.Courier, 12), PdfColor.Black, 50, 80);
        var back = RoundTrip(target);
        True(ContentOf(back.Pages[0]).Contains("(Original)") && !ContentOf(back.Pages[0]).Contains("(Stamped)"), "the first copy is as it was");
        True(ContentOf(back.Pages[1]).Contains("(Original)") && ContentOf(back.Pages[1]).Contains("(Stamped)"), "the second copy has what was drawn on it");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static async Task ObjectsThatNameEachOtherInARingAreCopiedAgainOnlyWhenTheyLeadToAPage(bool opened)
    {
        var made = new PdfDocument();
        var page = made.AddPage();
        // Two actions that each run the other next. One of them goes to the page.
        var goes = new PdfDictionary { ["S"] = new PdfName("GoTo"), ["D"] = new PdfArray(new PdfObject[] { page.Ref, new PdfName("Fit") }) };
        var then = new PdfDictionary { ["S"] = new PdfName("Named"), ["N"] = new PdfName("NextPage") };
        var toPage = new PdfRef(goes);
        then["Next"] = toPage;
        goes["Next"] = new PdfRef(then);
        // And two that lead to no page.
        var one = new PdfDictionary { ["S"] = new PdfName("URI"), ["URI"] = Text("https://example.com/one") };
        var two = new PdfDictionary { ["S"] = new PdfName("URI"), ["URI"] = Text("https://example.com/two") };
        var nowhere = new PdfRef(one);
        two["Next"] = nowhere;
        one["Next"] = new PdfRef(two);
        PdfRef Link(PdfRef action) => new(new PdfDictionary
        {
            ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Link"), ["Rect"] = new PdfArray(10, 10, 110, 30), ["A"] = action,
        });
        page.Dictionary["Annots"] = Refs(Link(toPage), Link(nowhere));
        var source = PageTests.NewOrOpened(made, opened);

        // A ring must not keep the import going round: it has to finish, and well within this time.
        byte[] saved = await Task.Run(() =>
        {
            var target = new PdfDocument();
            target.ImportPages(source);
            target.ImportPages(source);
            return target.ToArray();
        }, TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        var back = PdfDocument.Open(saved);
        var links = back.Pages.Select(AnnotationsOf).ToList();
        for (int i = 0; i < 2; i++)
        {
            var action = links[i][0].GetDict("A")!;
            True(ReferenceEquals(action.GetArray("D")![0], back.Pages[i].Dictionary), "the link leads to its own copy of the page");
            True(ReferenceEquals(action.GetDict("Next")!.GetDict("Next"), action), "and the two actions still name each other");
        }
        True(!ReferenceEquals(links[0][0].GetDict("A"), links[1][0].GetDict("A")), "each copy has its own action that goes to the page");
        True(ReferenceEquals(links[0][1].GetDict("A"), links[1][1].GetDict("A")), "the copies share the actions that lead to no page");
        Equal("https://example.com/two", links[1][1].GetDict("A")!.GetDict("Next")!.GetText("URI"));
    }

    /// <summary>A link to a page, with the page given in each of the ways a file can give it.</summary>
    private static PdfRef LinkTo(PdfPage page, int way)
    {
        var destination = new PdfArray(new PdfObject[] { page.Ref, new PdfName("Fit") });
        var action = new PdfDictionary { ["S"] = new PdfName("GoTo"), ["D"] = destination };
        var link = new PdfDictionary { ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Link"), ["Rect"] = new PdfArray(10, 10, 110, 30) };
        switch (way)
        {
            case 0: link["Dest"] = destination; break;
            case 1: link["Dest"] = new PdfRef(destination); break;
            case 2: link["A"] = action; break;
            default: link["A"] = new PdfRef(action); break;
        }
        return new PdfRef(link);
    }

    /// <summary>For each page, the numbers of the pages that its links lead to.</summary>
    private static string LinksLeadTo(PdfDocument doc)
    {
        var pages = doc.Pages.Select(page => page.Dictionary).ToList();
        return string.Join(" | ", doc.Pages.Select(page => string.Join(",", AnnotationsOf(page).Where(annotation => annotation.GetName("Subtype") == "Link")
            .Select(link => pages.FindIndex(to => ReferenceEquals(to, (link.GetArray("Dest") ?? link.GetDict("A")!.GetArray("D")!)[0]))))));
    }

    [Theory]
    // The whole document twice: the links of each copy stay within it.
    [InlineData(false, "0:3 0:3", "0,1,2,0 | 0 |  | 3,4,5,3 | 3 | ")]
    [InlineData(true, "0:3 0:3", "0,1,2,0 | 0 |  | 3,4,5,3 | 3 | ")]
    // The first page again by itself: it leads to itself, and to the copies of the other pages that are there.
    [InlineData(true, "0:3 0:1", "0,1,2,0 | 0 |  | 3,1,2,3")]
    // The first page twice, then the second page: both copies lead to it, and it leads to the copy made last.
    [InlineData(false, "0:1 0:1 1:1", "0,2,0 | 1,2,1 | 1")]
    [InlineData(true, "0:1 0:1 1:1", "0,2,0 | 1,2,1 | 1")]
    // A second copy of the first page in one call with the first copy of the second page.
    [InlineData(true, "0:1 0:2", "0,2,0 | 1,2,1 | 1")]
    // The first page three times and nothing else: what led to the other pages is gone.
    [InlineData(true, "0:1 0:1 0:1", "0,0 | 1,1 | 2,2")]
    // Each of two pages twice, in a call each. A link goes by the calls, whatever copy it is on: both copies of
    // the first page lead to the first copy of the second, which was made next, and both copies of the second
    // page lead to the second copy of the first, which was made last.
    [InlineData(false, "0:1 0:1 1:1 1:1", "0,2,0 | 1,2,1 | 1 | 1")]
    [InlineData(true, "0:1 0:1 1:1 1:1", "0,2,0 | 1,2,1 | 1 | 1")]
    // A second copy of the first page in one call with a third copy of the second: they lead to each other.
    [InlineData(true, "0:2 1:1 0:2", "0,1,0 | 0 | 0 | 3,4,3 | 3")]
    public static void ALinkOnACopyOfAPageLeadsToTheCopyMadeInTheSameCallOrElseTheOneMadeLast(bool opened, string calls, string expected)
    {
        var made = new PdfDocument();
        var pages = new[] { made.AddPage(), made.AddPage(), made.AddPage() };
        // The first page leads to itself, to the second page, to the third and to itself again; the second to the first.
        pages[0].Dictionary["Annots"] = Refs(LinkTo(pages[0], 0), LinkTo(pages[1], 1), LinkTo(pages[2], 2), LinkTo(pages[0], 3));
        pages[1].Dictionary["Annots"] = Refs(LinkTo(pages[0], 3));
        var source = PageTests.NewOrOpened(made, opened);

        var target = new PdfDocument();
        foreach (string call in calls.Split(' '))
            target.ImportPages(source, int.Parse(call.Split(':')[0]), int.Parse(call.Split(':')[1]));
        byte[] saved = target.ToArray();
        var back = PdfDocument.Open(saved);
        Equal(expected, LinksLeadTo(back));
        Equal(back.Pages.Count, PageTests.Reachable(saved).PageObjects);
        Equal(back.Pages.Sum(page => AnnotationsOf(page).Count), back.Pages.SelectMany(AnnotationsOf).Distinct<PdfDictionary>(ReferenceEqualityComparer.Instance).Count(), "every link is on one page:");
    }

    /// <summary>
    /// A link that gives its target by name, in each of the ways a file can: a name or a string, in the link or
    /// in its action.
    /// </summary>
    private static PdfRef LinkToName(PdfObject name, bool inAction) => new(new PdfDictionary
    {
        ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Link"), ["Rect"] = new PdfArray(10, 10, 110, 30),
        [inAction ? "A" : "Dest"] = inAction ? new PdfDictionary { ["S"] = new PdfName("GoTo"), ["D"] = name } : name,
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void NamedDestinationsAreNotCopiedSoALinkThatNamesOneKeepsTheNameOnEveryCopy(bool opened)
    {
        var made = new PdfDocument();
        var first = made.AddPage();
        var second = made.AddPage();
        second.Graphics.DrawString("SECRET page", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 50, 50);
        first.Dictionary["Annots"] = Refs(LinkToName(new PdfName("old-style"), false), LinkToName(Text("to-first"), false), LinkToName(Text("to-second"), true));
        // The names are in the document, in both of the tables a file can have. One leads to the page that is
        // not imported.
        PdfArray To(PdfPage page) => new(new PdfObject[] { page.Ref, new PdfName("Fit") });
        made.Catalog["Dests"] = new PdfDictionary { ["old-style"] = To(first) };
        made.Catalog["Names"] = new PdfDictionary
        {
            ["Dests"] = new PdfDictionary { ["Names"] = new PdfArray(new PdfObject[] { Text("to-first"), To(first), Text("to-second"), new PdfDictionary { ["D"] = To(second) } }) },
        };
        var source = PageTests.NewOrOpened(made, opened);

        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);
        target.ImportPages(source, 0, 1);
        byte[] saved = target.ToArray();
        var (pageObjects, text) = PageTests.Reachable(saved);
        Equal(2, pageObjects, "the tables of names do not bring the page that was not imported:");
        Assert.DoesNotContain("SECRET", text);
        var back = PdfDocument.Open(saved);
        True(!back.Catalog.ContainsKey("Dests") && !back.Catalog.ContainsKey("Names"), "the target has neither table of names");
        var copies = back.Pages.Select(AnnotationsOf).ToList();
        for (int i = 0; i < 2; i++)
        {
            // The links are still there, each with the name it had, which no table of the target explains.
            Equal(3, copies[i].Count);
            Equal("old-style", (copies[i][0].Get("Dest") as PdfName)?.Value);
            Equal("to-first", (copies[i][1].Get("Dest") as PdfString)?.ToText());
            Equal("to-second", (copies[i][2].GetDict("A")!.Get("D") as PdfString)?.ToText());
            foreach (var link in copies[i]) Equal(i, PageThatLists(back, link), "the link is on page");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AFieldTakenOutWithARemovedPageIsNotPutBackByALaterImport(bool secondCopies)
    {
        // The form has a third page, so that the importer that brought the fields has a page left to bring.
        var made = TwoPageForm();
        made.AddPage().Graphics.DrawString("Third page", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 50, 50);
        var source = PdfDocument.Open(made.ToArray());
        var other = new PdfDocument();
        other.AddPage().Graphics.DrawString("Other", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 50, 50);
        string[] secrets = { "(SECRET-VALUE)", "(SECRET-APPEARANCE)", "(SECRET-NESTED-VALUE)", "(SECRET-CAPTION)", "(SECRET-OPTION)" };
        static int Times(string file, string what) => file.Split(what).Length - 1;

        // The first two pages, or with second copies the whole form and then the first two pages again. The copy
        // of the second page that came last is removed. With second copies its first copy stays, and holds
        // everything once.
        var target = new PdfDocument();
        if (secondCopies) target.ImportPages(source);
        target.ImportPages(source, 0, 2);
        int stay = secondCopies ? 1 : 0;
        string before = PageTests.SavedInTheClear(target);
        foreach (string secret in secrets) Equal(stay + 1, Times(before, secret), "control: before the page is removed, the file holds " + secret);
        target.RemovePage(target.Pages.Count - 1);
        Equal(stay, Times(PageTests.SavedInTheClear(target), secrets[0]));

        // The third page of the same source, through the importer that brought the fields of the removed page:
        // the one that makes the first copies, or the one that makes the second copies. It puts its lists of
        // fields together anew, and what went with the removed page is not in them. Nor is it when another
        // document comes after that.
        target.ImportPages(source, 2, 1);
        string names = secondCopies
            ? "public, SECRET-FIELD, shared, section.first, section.SECRET-NESTED, HIDDEN-FIELD, choice, reset, public_2, shared_2, section_2.first, HIDDEN-FIELD_2, choice_2, reset_2"
            : "public, shared, section.first, HIDDEN-FIELD, choice, reset";
        Equal(names, Names(target), "the form as it is before the document is saved:");
        target.ImportPages(other);
        Equal(names, Names(target), "and after another document came:");
        string file = PageTests.SavedInTheClear(target);
        foreach (string secret in secrets) Equal(stay, Times(file, secret), "after the later import, the file holds " + secret);
        Equal(names, Names(PdfDocument.Open(Encoding.Latin1.GetBytes(file))));
    }

    [Fact]
    public static void ASecondCopyOfAPageDoesNotBringWhatWentWithARemovedPage()
    {
        var source = PdfDocument.Open(TwoPageForm().ToArray());
        var other = new PdfDocument();
        other.AddPage().Graphics.DrawString("Other", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 50, 50);
        var target = new PdfDocument();
        target.ImportPages(source);
        target.RemovePage(1);
        Assert.DoesNotContain("SECRET-VALUE", PageTests.Reachable(target.ToArray()).Text);

        // The first page again. It is a second copy, which an importer of its own makes: the one that brought
        // the fields of the removed page is not asked, and the new one brings what is shown on the first page.
        target.ImportPages(source, 0, 1);
        target.ImportPages(other);
        const string names = "public, shared, section.first, HIDDEN-FIELD, choice, reset, public_2, shared_2, section_2.first, choice_2, reset_2";
        Equal(names, Names(target), "the form as it is before the document is saved:");
        byte[] saved = target.ToArray();
        var text = PageTests.Reachable(saved).Text;
        foreach (string secret in new[] { "SECRET-VALUE", "SECRET-APPEARANCE", "SECRET-NESTED-VALUE", "SECRET-CAPTION", "SECRET-OPTION" })
            Assert.DoesNotContain(secret, text);
        Equal(names, Names(PdfDocument.Open(saved)));
    }

    /// <summary>A form of three pages: a field of its own on each, and one field with a widget on every page.</summary>
    private static PdfDocument ThreePageForm()
    {
        var doc = new PdfDocument();
        var pages = new[] { doc.AddPage(), doc.AddPage(), doc.AddPage() };
        var text = new PdfName("Tx");
        var own = pages.Select((page, i) => Widget(page, ("FT", text), ("T", Text("own" + i)), ("V", Text("OWN-VALUE-" + i)))).ToArray();
        var widgets = pages.Select((page, i) => Widget(page, ("TU", Text("WIDGET-" + i)))).ToArray();
        var every = Group("every", Refs(widgets), ("FT", text), ("V", Text("EVERY-VALUE")));
        for (int i = 0; i < 3; i++) pages[i].Dictionary["Annots"] = Refs(own[i], widgets[i]);
        doc.Catalog["AcroForm"] = new PdfDictionary { ["Fields"] = Refs(own[0], own[1], every, own[2]) };
        return doc;
    }

    private static string Tooltips(PdfDocument doc, string name) =>
        string.Join(", ", FieldAtTop(doc, name).GetArray("Kids")!.Items.Select(item => ((PdfDictionary)item.Resolve()).GetText("TU")));

    [Fact]
    public static void WhatWentWithARemovedPageIsNotPutBackWhenAnotherPageArrives()
    {
        var source = PdfDocument.Open(ThreePageForm().ToArray());
        var target = new PdfDocument();
        target.ImportPages(source, 0, 2);
        target.RemovePage(1);
        byte[] between = target.ToArray();
        Equal("own0, every", Names(PdfDocument.Open(between)));
        Assert.DoesNotContain("WIDGET-1", PageTests.Reachable(between).Text);

        // The third page brings a field of its own and a third widget of the field shown on every page. Both
        // lists are put together anew, and what went with the removed page is in neither.
        target.ImportPages(source, 2, 1);
        Equal("own0, every, own2", Names(target));
        byte[] saved = target.ToArray();
        var text = PageTests.Reachable(saved).Text;
        Assert.DoesNotContain("OWN-VALUE-1", text);
        Assert.DoesNotContain("WIDGET-1", text);
        var back = PdfDocument.Open(saved);
        Equal("own0, every, own2", Names(back));
        Equal("WIDGET-0, WIDGET-2", Tooltips(back, "every"));
    }

    [Fact]
    public static void AFieldThatWentWithItsOnlyPageComesBackWithAnotherPageThatShowsIt()
    {
        var source = PdfDocument.Open(ThreePageForm().ToArray());
        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);
        target.RemovePage(0);
        True(PdfDocument.Open(SavedWithoutItsPages(target)).Form is null, "control: with its only page gone, the form is gone");

        // The field shown on every page was taken out with the first page. The second page shows it again.
        target.ImportPages(source, 1, 1);
        Equal("own1, every", Names(target));
        target.Form!["every"].SetValue("Filled in");
        byte[] saved = target.ToArray();
        Assert.DoesNotContain("OWN-VALUE-0", PageTests.Reachable(saved).Text);
        Assert.DoesNotContain("WIDGET-0", PageTests.Reachable(saved).Text);
        var back = PdfDocument.Open(saved);
        Equal("own1, every", Names(back));
        Equal("WIDGET-1", Tooltips(back, "every"));
        Equal("Filled in", back.Form!["every"].Value);
        var widget = (PdfDictionary)back.Pages[0].Dictionary.GetArray("Annots")!.Items[1].Resolve();
        True(ReferenceEquals(widget.Get("Parent"), FieldAtTop(back, "every")), "the widget on the page belongs to the field in the form");

        // A page that was removed and is imported again brings its own field back with it.
        target.RemovePage(0);
        _ = SavedWithoutItsPages(target);
        target.ImportPages(source, 1, 1);
        saved = target.ToArray();
        Equal(1, PageTests.Reachable(saved).PageObjects);
        Equal("own1, every", Names(PdfDocument.Open(saved)));
    }

    [Fact]
    public static void AFormThatWentWithItsPagesGetsItsSettingsAgainWhenFieldsComeBack()
    {
        var source = PdfDocument.Open(TwoPageForm().ToArray());
        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);
        target.RemovePage(0);
        True(PdfDocument.Open(SavedWithoutItsPages(target)).Catalog.GetDict("AcroForm") is null, "control: with its only page gone, the form is gone");

        target.ImportPages(source, 1, 1);
        var back = OfAFaultySource(target);
        Equal("widget SECRET-STRAY on page 0 is not reached from the form's fields", string.Join("; ", FieldTree.Faults(back)));
        var form = back.Catalog.GetDict("AcroForm")!;
        True(form.GetDict("DR")?.GetDict("Font")?.ContainsKey("Helv") == true, "the font that the fields' text settings name is in the form again");
        Equal(source.Catalog.GetDict("AcroForm")!.GetText("DA"), form.GetText("DA"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AnAnnotationOfAnotherPageIsNotBroughtByWhatNamesIt(bool opened)
    {
        // A button can hide or show an annotation of another page. That annotation belongs to its own page.
        var made = new PdfDocument();
        var first = made.AddPage();
        var second = made.AddPage();
        var note = new PdfRef(new PdfDictionary
        {
            ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("FreeText"), ["P"] = second.Ref,
            ["Rect"] = new PdfArray(10, 10, 110, 30), ["Contents"] = Text("SECRET-NOTE"), ["AP"] = Appearance("SECRET-NOTE-APPEARANCE"),
        });
        var button = Widget(first, ("FT", new PdfName("Btn")), ("T", Text("toggle")), ("Ff", new PdfNumber(1 << 16)),
            ("A", new PdfDictionary { ["S"] = new PdfName("Hide"), ["T"] = Refs(note) }));
        first.Dictionary["Annots"] = Refs(button);
        second.Dictionary["Annots"] = Refs(note);
        made.Catalog["AcroForm"] = new PdfDictionary { ["Fields"] = Refs(button) };
        var source = PageTests.NewOrOpened(made, opened);

        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);
        var (pageObjects, text) = PageTests.Reachable(target.ToArray());
        Equal(1, pageObjects);
        Assert.DoesNotContain("SECRET", text);

        // When its page comes, the annotation comes with it, and the button finds it.
        target.ImportPages(source, 1, 1);
        var back = RoundTrip(target);
        var copied = (PdfDictionary)back.Pages[1].Dictionary.GetArray("Annots")!.Items[0].Resolve();
        Equal("SECRET-NOTE", copied.GetText("Contents"));
        var action = ((PdfDictionary)back.Pages[0].Dictionary.GetArray("Annots")!.Items[0].Resolve()).GetDict("A")!;
        True(ReferenceEquals(action.GetArray("T")!.Items[0].Resolve(), copied), "the button names the annotation on the second page");
    }

    private static PdfRef Link(PdfPage page, PdfRef hides) => new(new PdfDictionary
    {
        ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Link"), ["P"] = page.Ref, ["Rect"] = new PdfArray(10, 10, 110, 30),
        ["A"] = new PdfDictionary { ["S"] = new PdfName("Hide"), ["T"] = Refs(hides) },
    });

    [Fact]
    public static void AnAnnotationAddedToAnotherPageBetweenTwoImportsStaysBehind()
    {
        var made = new PdfDocument();
        for (int i = 0; i < 3; i++) made.AddPage();
        var source = PdfDocument.Open(made.ToArray());
        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);

        // The second page gets a note after the first import, and the third page gets a link that hides it.
        var note = new PdfRef(new PdfDictionary
        {
            ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Text"), ["P"] = source.Pages[1].Ref,
            ["Rect"] = new PdfArray(10, 10, 30, 30), ["Contents"] = Text("SECRET-LATE-NOTE"),
        });
        source.Pages[1].Dictionary["Annots"] = Refs(note);
        source.Pages[2].Dictionary["Annots"] = Refs(Link(source.Pages[2], note));
        target.ImportPages(source, 2, 1);
        var (pageObjects, text) = PageTests.Reachable(target.ToArray());
        Equal(2, pageObjects);
        Assert.DoesNotContain("SECRET", text);

        target.ImportPages(source, 1, 1);
        True(PageTests.Reachable(target.ToArray()).Text.Contains("SECRET-LATE-NOTE"), "the note comes with its own page");
    }

    [Fact]
    public static void WhatAnotherPageListsAsAnAnnotationStaysBehindUnlessItSaysItIsSomethingElse()
    {
        var made = new PdfDocument();
        var first = made.AddPage();
        var second = made.AddPage();
        // An annotation should say that it is one and where it is. This one says neither.
        var bare = new PdfRef(new PdfDictionary { ["Subtype"] = new PdfName("Text"), ["Contents"] = Text("SECRET-BARE-NOTE") });
        // And a file can list anything as an annotation: here, the font that the first page is set in.
        var font = new PdfRef(new PdfDictionary { ["Type"] = new PdfName("Font"), ["Subtype"] = new PdfName("Type1"), ["BaseFont"] = new PdfName("Helvetica") });
        first.Dictionary["Resources"] = new PdfDictionary { ["Font"] = new PdfDictionary { ["F1"] = font } };
        first.Dictionary["Annots"] = Refs(Link(first, bare));
        second.Dictionary["Annots"] = Refs(bare, font);
        var source = PdfDocument.Open(made.ToArray());

        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);
        byte[] saved = target.ToArray();
        Assert.DoesNotContain("SECRET", PageTests.Reachable(saved).Text);
        var back = PdfDocument.Open(saved);
        Equal("Helvetica", back.Pages[0].Dictionary.GetDict("Resources")!.GetDict("Font")!.GetDict("F1")!.GetName("BaseFont"));
    }

    [Fact]
    public static void AFieldTakenOffTheSourcesFormBetweenTwoImportsStillGetsItsWidgets()
    {
        var source = PdfDocument.Open(ThreePageForm().ToArray());
        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);

        var listed = source.Catalog.GetDict("AcroForm")!.GetArray("Fields")!;
        listed.Items.RemoveAll(item => ReferenceEquals(item.Resolve(), FieldAtTop(source, "every")));
        target.ImportPages(source, 1, 1);
        var back = RoundTrip(target);
        Equal("own0, own1, every", Names(back), "what the target has it keeps");
        Equal("WIDGET-0, WIDGET-1", Tooltips(back, "every"));
        var widget = (PdfDictionary)back.Pages[1].Dictionary.GetArray("Annots")!.Items[1].Resolve();
        True(ReferenceEquals(widget.Get("Parent"), FieldAtTop(back, "every")), "the widget on the second page belongs to the field that lists it");
    }

    [Fact]
    public static void AFieldThatGetsItsFirstKidsBetweenTwoImportsListsThem()
    {
        var made = new PdfDocument();
        var first = made.AddPage();
        made.AddPage();
        var solo = Widget(first, ("FT", new PdfName("Tx")), ("T", Text("solo")), ("V", Text("Solo value")));
        first.Dictionary["Annots"] = Refs(solo);
        made.Catalog["AcroForm"] = new PdfDictionary { ["Fields"] = Refs(solo) };
        var source = PdfDocument.Open(made.ToArray());
        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);

        // The field was copied whole. Now it gets a widget on the second page as its kid.
        var field = FieldAtTop(source, "solo");
        var item = (PdfRef)source.Catalog.GetDict("AcroForm")!.GetArray("Fields")!.Items[0];
        var kid = Widget(source.Pages[1], ("TU", Text("KID")), ("Parent", item));
        field["Kids"] = Refs(kid);
        source.Pages[1].Dictionary["Annots"] = Refs(kid);
        target.ImportPages(source, 1, 1);
        // The field is still a widget on the first page as well, in the source and so in the copy, which a form
        // must not be: a field with kids is not a widget. FieldsWithKidsThatComeLaterAreSoundWhenTheSourceIs has the
        // sound version of this.
        True(FieldTree.Faults(source).Count == 1, "control: the source's form is faulty");
        var back = OfAFaultySource(target);
        Equal(string.Join("; ", FieldTree.Faults(source)), string.Join("; ", FieldTree.Faults(back)), "the copy has the fault of the source and no other:");
        Equal("solo", Names(back));
        Equal("KID", Tooltips(back, "solo"));
        var widget = (PdfDictionary)back.Pages[1].Dictionary.GetArray("Annots")!.Items[0].Resolve();
        True(ReferenceEquals(widget.Get("Parent"), FieldAtTop(back, "solo")), "the new widget belongs to the field that lists it");
        Equal("Solo value", back.Form!["solo"].Value);
    }

    [Fact]
    public static void WidgetsComeWithTheirPageWhenTheSourcesFormIsTakenAwayBetweenTwoImports()
    {
        var source = PdfDocument.Open(ThreePageForm().ToArray());
        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);
        source.Catalog.Remove("AcroForm");

        target.ImportPages(source, 1, 1);
        // The widgets of the second page are those of a source without a form, so the one of a field of its own is
        // reached from no form.
        var back = OfAFaultySource(target);
        Equal("field own1 on page 1 is not reached from the form's fields", string.Join("; ", FieldTree.Faults(back)));
        var annotations = back.Pages[1].Dictionary.GetArray("Annots")!;
        Equal(2, annotations.Count);
        Equal("own1", ((PdfDictionary)annotations.Items[0].Resolve()).GetText("T"));
        Equal("WIDGET-1", ((PdfDictionary)annotations.Items[1].Resolve()).GetText("TU"));
        Equal("own0, every", Names(back), "what the target has it keeps, and a field of no form is put in none");
    }

    [Theory]
    [InlineData("two pages at once")]
    [InlineData("two pages one by one")]
    [InlineData("two pages the other way round")]
    [InlineData("the first page twice, then both")]
    [InlineData("both pages twice")]
    [InlineData("the first page, removed, then the second")]
    [InlineData("three pages one by one")]
    [InlineData("three pages, two of them, one removed, then the third")]
    [InlineData("the second of three pages twice, then the others")]
    [InlineData("a form merged with itself")]
    public static void TheFieldTreeOfImportedPagesReachesEveryWidgetOnceWhenTheSourcesDoes(string order)
    {
        var two = PdfDocument.Open(TwoPageForm(sound: true).ToArray());
        var three = PdfDocument.Open(ThreePageForm().ToArray());
        FieldTree.IsSound(two, "control: the two-page source");
        FieldTree.IsSound(three, "control: the three-page source");
        var target = new PdfDocument();
        switch (order)
        {
            case "two pages at once": target.ImportPages(two); break;
            case "two pages one by one": target.ImportPages(two, 0, 1); target.ImportPages(two, 1, 1); break;
            case "two pages the other way round": target.ImportPages(two, 1, 1); target.ImportPages(two, 0, 1); break;
            case "the first page twice, then both": target.ImportPages(two, 0, 1); target.ImportPages(two, 0, 1); target.ImportPages(two); break;
            case "both pages twice": target.ImportPages(two); target.ImportPages(two); break;
            case "the first page, removed, then the second": target.ImportPages(two, 0, 1); target.RemovePage(0); _ = SavedWithoutItsPages(target); target.ImportPages(two, 1, 1); break;
            case "three pages one by one": for (int i = 0; i < 3; i++) target.ImportPages(three, i, 1); break;
            case "three pages, two of them, one removed, then the third": target.ImportPages(three, 0, 2); target.RemovePage(1); target.ImportPages(three, 2, 1); break;
            case "the second of three pages twice, then the others": target.ImportPages(three, 1, 1); target.ImportPages(three, 1, 1); target.ImportPages(three, 0, 1); target.ImportPages(three, 2, 1); break;
            default: target = PdfDocument.Merge(PdfDocument.Open(Asset("form.pdf")), PdfDocument.Open(Asset("form.pdf"))); break;
        }
        var back = RoundTrip(target);
        True(back.Pages.SelectMany(AnnotationsOf).Any(annotation => annotation.GetName("Subtype") == "Widget"), "control: the copy has widgets");
        FieldTree.IsSound(back, order + ":");
    }

    /// <summary>
    /// A sound three-page form whose fields are groups inside groups: "outer" holds "middle" and "solo", a field that is
    /// its own widget on the second page; "middle" holds "inner" and "last", its own widget on the third page; "inner"
    /// has a widget on every page. Each page also has a field of its own.
    /// </summary>
    private static PdfDocument NestedForm()
    {
        var doc = new PdfDocument();
        var pages = new[] { doc.AddPage(), doc.AddPage(), doc.AddPage() };
        var text = new PdfName("Tx");
        var own = pages.Select((page, i) => Widget(page, ("FT", text), ("T", Text("own" + i)))).ToArray();
        var widgets = pages.Select((page, i) => Widget(page, ("TU", Text("INNER-" + i)))).ToArray();
        var inner = Group("inner", Refs(widgets), ("FT", text), ("V", Text("INNER-VALUE")));
        var last = Widget(pages[2], ("FT", text), ("T", Text("last")));
        var middle = Group("middle", Refs(inner, last));
        var solo = Widget(pages[1], ("FT", text), ("T", Text("solo")));
        var outer = Group("outer", Refs(middle, solo));
        pages[0].Dictionary["Annots"] = Refs(own[0], widgets[0]);
        pages[1].Dictionary["Annots"] = Refs(widgets[1], own[1], solo);
        pages[2].Dictionary["Annots"] = Refs(last, widgets[2], own[2]);
        doc.Catalog["AcroForm"] = new PdfDictionary { ["Fields"] = Refs(own[0], outer, own[1], own[2]) };
        return doc;
    }

    [Theory]
    [InlineData("three pages at once")]
    [InlineData("three pages one by one")]
    [InlineData("three pages the other way round")]
    [InlineData("the second page twice, then all")]
    [InlineData("all pages twice")]
    [InlineData("the first page, removed, then the others")]
    [InlineData("two pages, one removed, then the third")]
    [InlineData("the third page, saved, then the first")]
    [InlineData("a form merged with itself")]
    [InlineData("the same document merged with itself")]
    [InlineData("the third page twice, then the second twice, then the first")]
    [InlineData("the first page twice, then the third")]
    public static void TheFieldTreeOfImportedPagesWithGroupsInsideGroupsReachesEveryWidgetOnce(string order)
    {
        foreach (bool opened in new[] { true, false }) FieldTreeOfNestedImport(order, opened);
    }

    private static void FieldTreeOfNestedImport(string order, bool opened)
    {
        var source = opened ? PdfDocument.Open(NestedForm().ToArray()) : NestedForm();
        FieldTree.IsSound(source, "control: the source");
        var target = new PdfDocument();
        switch (order)
        {
            case "three pages at once": target.ImportPages(source); break;
            case "three pages one by one": for (int i = 0; i < 3; i++) target.ImportPages(source, i, 1); break;
            case "three pages the other way round": for (int i = 2; i >= 0; i--) target.ImportPages(source, i, 1); break;
            case "the second page twice, then all": target.ImportPages(source, 1, 1); target.ImportPages(source, 1, 1); target.ImportPages(source); break;
            case "all pages twice": target.ImportPages(source); target.ImportPages(source); break;
            case "the first page, removed, then the others": target.ImportPages(source, 0, 1); target.RemovePage(0); _ = SavedWithoutItsPages(target); target.ImportPages(source, 1, 2); break;
            case "two pages, one removed, then the third": target.ImportPages(source, 0, 2); target.RemovePage(1); target.ImportPages(source, 2, 1); break;
            case "the third page, saved, then the first": target.ImportPages(source, 2, 1); target = PdfDocument.Open(target.ToArray()); target.ImportPages(source, 0, 1); break;
            case "the same document merged with itself": target = PdfDocument.Merge(source, source); break;
            case "the third page twice, then the second twice, then the first":
                foreach (int page in new[] { 2, 2, 1, 1, 0 }) target.ImportPages(source, page, 1);
                break;
            case "the first page twice, then the third": foreach (int page in new[] { 0, 0, 2 }) target.ImportPages(source, page, 1); break;
            default: target = PdfDocument.Merge(source, PdfDocument.Open(NestedForm().ToArray())); break;
        }
        var back = RoundTrip(target);
        True(back.Pages.SelectMany(AnnotationsOf).Count(annotation => annotation.GetName("Subtype") == "Widget") >= 2, "control: the copy has widgets");
        FieldTree.IsSound(back, $"{order} ({(opened ? "opened" : "made")}):");
    }

    [Fact]
    public static void FieldsWithKidsThatComeLaterAreSoundWhenTheSourceIs()
    {
        // A field that is shown on no page comes once every page has been imported, whole. Then the source shows it
        // on a page that is added, as its first kid, and that page is imported.
        var made = new PdfDocument();
        made.AddPage();
        var solo = new PdfRef(new PdfDictionary { ["FT"] = new PdfName("Tx"), ["T"] = Text("solo"), ["V"] = Text("Solo value") });
        made.Catalog["AcroForm"] = new PdfDictionary { ["Fields"] = Refs(solo) };
        var source = PdfDocument.Open(made.ToArray());
        var target = new PdfDocument();
        target.ImportPages(source);
        Equal("solo", Names(target), "control: the field came whole");

        var added = source.AddPage();
        var item = (PdfRef)source.Catalog.GetDict("AcroForm")!.GetArray("Fields")!.Items[0];
        var kid = Widget(added, ("TU", Text("KID")), ("Parent", item));
        ((PdfDictionary)item.Resolve())["Kids"] = Refs(kid);
        added.Dictionary["Annots"] = Refs(kid);
        FieldTree.IsSound(source, "control: the source");
        target.ImportPages(source, 1, 1);
        var back = RoundTrip(target);
        FieldTree.IsSound(back);
        Equal("solo", Names(back));
        Equal("KID", Tooltips(back, "solo"));
        Equal("Solo value", back.Form!["solo"].Value);
    }

    [Fact]
    public static void AFieldThatComesBackKeepsItsNameUnlessThatWasTakenMeanwhile()
    {
        var a = PdfDocument.Open(OnePageForm("x").ToArray());
        var b = PdfDocument.Open(OnePageForm("x").ToArray());

        // The second document's field is renamed, leaves with its page and comes back under the same name.
        var target = new PdfDocument();
        target.ImportPages(a);
        target.ImportPages(b);
        target.RemovePage(1);
        _ = target.ToArray();
        Equal("x", Names(target));
        target.ImportPages(b);
        Equal("x, x_2", Names(RoundTrip(target)));

        // The first document's field leaves, and the second document's field takes its name. When the first one
        // comes back, that name is taken.
        target = new PdfDocument();
        target.ImportPages(a);
        target.RemovePage(0);
        _ = SavedWithoutItsPages(target);
        target.ImportPages(b);
        Equal("x", Names(target));
        target.ImportPages(a);
        var back = RoundTrip(target);
        Equal("x, x_2", Names(back));
        back.Form!["x_2"].SetValue("Filled in");
        Equal("value of x", back.Form!["x"].Value);
    }

    [Fact]
    public static void WidgetsOfAPageRemovedFromTheSourceStayBehind()
    {
        // The source's own page was removed and the source was not saved since. Every page it still has is imported.
        var source = PdfDocument.Open(TwoPageForm().ToArray());
        source.RemovePage(1);
        var target = new PdfDocument();
        target.ImportPages(source);
        var (pageObjects, text) = PageTests.Reachable(target.ToArray());
        Equal(1, pageObjects);
        foreach (string secret in Secrets) Assert.DoesNotContain(secret, text);
        True(text.Contains("HIDDEN-FIELD"), "a field that is shown nowhere comes once every page the source has is imported");
    }

    [Fact]
    public static void PagesOfADocumentThatWasItselfMadeByImportingCanBeImported()
    {
        var first = PdfDocument.Open(ThreePageForm().ToArray());
        var between = new PdfDocument();
        between.ImportPages(first, 0, 2);
        between.Form!["own0"].SetValue("Set in between");

        // Neither the document in between nor the target was saved.
        var target = new PdfDocument();
        target.ImportPages(between, 0, 1);
        byte[] saved = target.ToArray();
        var text = PageTests.Reachable(saved).Text;
        Assert.DoesNotContain("OWN-VALUE-1", text);
        Assert.DoesNotContain("WIDGET-1", text);
        var back = PdfDocument.Open(saved);
        Equal("own0, every", Names(back));
        Equal("Set in between", back.Form!["own0"].Value);
        Equal("WIDGET-0", Tooltips(back, "every"));
    }

    [Fact]
    public static void AValueSetOnTheTargetIsKeptWhenMorePagesArrive()
    {
        var source = PdfDocument.Open(ThreePageForm().ToArray());
        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);
        target.Form!["every"].SetValue("Set on the target");
        target.Form!["own0"].SetValue("Also set on the target");

        target.ImportPages(source, 1, 2);
        var back = RoundTrip(target);
        Equal("own0, own1, every, own2", Names(back));
        Equal("Set on the target", back.Form!["every"].Value);
        Equal("Also set on the target", back.Form!["own0"].Value);
        Equal("WIDGET-0, WIDGET-1, WIDGET-2", Tooltips(back, "every"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void FieldsAddedToTheSourceBetweenTwoImportsComeWithTheirPage(bool opened)
    {
        var source = PageTests.NewOrOpened(ThreePageForm(), opened);
        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);
        Equal("own0, every", Names(target));

        // A fourth page with a new field at the top of the form, and a new widget of the field shown on every
        // page, put first among its widgets.
        var late = source.AddPage();
        var field = Widget(late, ("FT", new PdfName("Tx")), ("T", Text("late")), ("V", Text("LATE-VALUE")));
        var widget = Widget(late, ("TU", Text("WIDGET-LATE")));
        late.Dictionary["Annots"] = Refs(field, widget);
        var form = source.Catalog.GetDict("AcroForm")!;
        form.GetArray("Fields")!.Items.Insert(0, field);
        var every = FieldAtTop(source, "every");
        ((PdfDictionary)widget.Value)["Parent"] = (PdfRef)form.GetArray("Fields")!.Items.Single(item => ReferenceEquals(item.Resolve(), every));
        every.GetArray("Kids")!.Items.Insert(0, widget);

        target.ImportPages(source, 3, 1);
        Equal("late, own0, every", Names(target));
        var back = RoundTrip(target);
        Equal("late, own0, every", Names(back));
        Equal("LATE-VALUE", back.Form!["late"].Value);
        Equal("WIDGET-LATE, WIDGET-0", Tooltips(back, "every"));
    }

    [Fact]
    public static void APageListedAsAFieldIsNotCopiedAsOne()
    {
        // A file can list anything as a field. A page that was not imported must not come along that way.
        var made = new PdfDocument();
        var first = made.AddPage();
        var second = made.AddPage();
        second.Graphics.DrawString("SECRET page", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 50, 50);
        var widget = Widget(first, ("FT", new PdfName("Tx")), ("T", Text("shown")));
        first.Dictionary["Annots"] = Refs(widget, second.Ref);
        made.Catalog["AcroForm"] = new PdfDictionary { ["Fields"] = Refs(widget, second.Ref) };
        var source = PdfDocument.Open(made.ToArray());

        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);
        byte[] saved = target.ToArray();
        var (pageObjects, text) = PageTests.Reachable(saved);
        Equal(1, pageObjects);
        Assert.DoesNotContain("SECRET", text);
        Equal("shown", Names(PdfDocument.Open(saved)));
    }

    [Fact]
    public static void MergingAFormWithItselfGivesEachFieldANameOfItsOwn()
    {
        var names = PdfDocument.Open(Asset("form.pdf")).Form!.Fields.Select(field => field.Name).ToList();
        Equal("name, agree, color", string.Join(", ", names.OrderBy(name => Array.IndexOf(new[] { "name", "agree", "color" }, name))));

        var merged = PdfDocument.Merge(PdfDocument.Open(Asset("form.pdf")), PdfDocument.Open(Asset("form.pdf")), PdfDocument.Open(Asset("form.pdf")));
        Equal(string.Join(", ", names.Concat(names.Select(name => name + "_2")).Concat(names.Select(name => name + "_3"))), Names(merged));

        // Each copy is filled in by itself, which is the point of the names.
        merged.Form!["name"].SetValue("First");
        merged.Form["name_2"].SetValue("Second");
        merged.Form["color_3"].SetValue("blue");
        merged.Form["agree_2"].SetChecked(true);
        var back = RoundTrip(merged);
        Equal(6, back.Pages.Count);
        Equal("First", back.Form!["name"].Value);
        Equal("Second", back.Form["name_2"].Value);
        True(string.IsNullOrEmpty(back.Form["name_3"].Value), "the third copy was not filled in");
        Equal("blue", back.Form["color_3"].Value);
        True(back.Form["color"].Value != "blue" && back.Form["color_2"].Value != "blue", "the other two radio groups kept their state");
        True(back.Form["agree_2"].IsChecked && !back.Form["agree"].IsChecked && !back.Form["agree_3"].IsChecked, "one check box of three is checked");
    }

    private static PdfDocument OnePageForm(params string[] names)
    {
        var doc = new PdfDocument();
        var page = doc.AddPage();
        var fields = names.Select(name => Widget(page, ("FT", new PdfName("Tx")), ("T", Text(name)), ("V", Text("value of " + name)))).ToArray();
        page.Dictionary["Annots"] = Refs(fields);
        // The font the fields are drawn in, so that a value that is set is drawn.
        var helvetica = new PdfDictionary { ["Type"] = new PdfName("Font"), ["Subtype"] = new PdfName("Type1"), ["BaseFont"] = new PdfName("Helvetica") };
        var resources = new PdfDictionary { ["Font"] = new PdfDictionary { ["Helv"] = new PdfRef(helvetica) } };
        doc.Catalog["AcroForm"] = new PdfDictionary { ["Fields"] = Refs(fields), ["DA"] = new PdfString(Encoding.ASCII.GetBytes("/Helv 0 Tf 0 g")), ["DR"] = resources };
        return doc;
    }

    [Fact]
    public static void ARenamedFieldDoesNotTakeANameItsOwnDocumentUses()
    {
        var target = new PdfDocument();
        target.ImportPages(OnePageForm("a", "b"));
        // The second document has a field called a_2 itself, so its a cannot become a_2.
        target.ImportPages(OnePageForm("a", "a_2", "c"));
        Equal("a, b, a_3, a_2, c", Names(target));
        var back = RoundTrip(target).Form!;
        Equal("value of a", back["a"].Value);
        Equal("value of a", back["a_3"].Value);
        Equal("value of a_2", back["a_2"].Value);
    }

    [Fact]
    public static void AFormOfTheTargetItselfKeepsItsNames()
    {
        var target = PdfDocument.Open(Asset("form.pdf"));
        target.Form!["name"].SetValue("Mine");
        var source = PdfDocument.Open(Asset("form.pdf"));
        source.Form!["name"].SetValue("Theirs");
        target.ImportPages(source);
        var back = RoundTrip(target).Form!;
        Equal("Mine", back["name"].Value);
        Equal("Theirs", back["name_2"].Value);
    }

    [Fact]
    public static void FieldsKeepTheTextSettingsOfTheFormTheyCameFrom()
    {
        // The first form sets the text of its fields in one font, the second in another. Neither field says so itself.
        PdfDocument Form(string name, string fontName, string baseFont)
        {
            var doc = OnePageForm(name);
            var form = doc.Catalog.GetDict("AcroForm")!;
            form["DA"] = new PdfString(Encoding.ASCII.GetBytes("/" + fontName + " 9 Tf 0 g"));
            form["Q"] = new PdfNumber(fontName == "Cour" ? 2 : 0);
            form["DR"] = new PdfDictionary
            {
                ["Font"] = new PdfDictionary
                {
                    [fontName] = new PdfRef(new PdfDictionary { ["Type"] = new PdfName("Font"), ["Subtype"] = new PdfName("Type1"), ["BaseFont"] = new PdfName(baseFont) }),
                },
            };
            return doc;
        }
        var merged = PdfDocument.Merge(PdfDocument.Open(Form("one", "Helv", "Helvetica").ToArray()), PdfDocument.Open(Form("two", "Cour", "Courier").ToArray()));
        merged.Form!["two"].SetValue("Filled in after merging");
        var back = RoundTrip(merged);
        var acro = back.Catalog.GetDict("AcroForm")!;
        Equal("Courier, Helvetica", string.Join(", ", acro.GetDict("DR")!.GetDict("Font")!.Entries.Values.Select(font => ((PdfDictionary)font.Resolve()).GetName("BaseFont")).Order()));
        Equal("/Helv 9 Tf 0 g", acro.GetText("DA"), "the form keeps the settings it had first");
        var two = FieldAtTop(back, "two");
        Equal("/Cour 9 Tf 0 g", two.GetText("DA"), "the field keeps what it took from its own form");
        Equal(2, two.GetInt("Q"));
        Equal("Filled in after merging", back.Form!["two"].Value);
        True(Encoding.Latin1.GetString(((PdfStream)two.GetDict("AP")!.Get("N")!).Decode()).Contains("/Cour 9 Tf"), "and is drawn in its own font");
    }

    [Fact]
    public static void ImportingAPageWithoutWidgetsBringsNoForm()
    {
        var source = PdfDocument.Open(Asset("form.pdf"));
        Equal(3, source.Form!.Fields.Count);
        Equal(0, source.Pages[1].Dictionary.GetArray("Annots")?.Count ?? 0, "the second page of form.pdf has no widgets");
        var part = new PdfDocument();
        part.ImportPages(source, 1, 1);
        True(part.Form is null, "no form before saving");
        var back = RoundTrip(part);
        True(back.Form is null && !back.Catalog.ContainsKey("AcroForm"), "and none in the saved file");
    }

    [Fact]
    public static void ChangingTheSourceAfterImportDoesNotChangeTheTarget()
    {
        var source = PdfDocument.Open(Asset("form.pdf"));
        string? atImport = source.Form!["name"].Value;
        var target = new PdfDocument();
        target.ImportPages(source);
        source.Form["name"].SetValue("LATE-EDIT");
        source.Pages[0].Graphics.DrawString("LATE-DRAWING", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 50, 50);
        source.Info.Title = "LATE-TITLE";
        _ = source.ToArray();

        byte[] saved = target.ToArray();
        Equal(atImport, PdfDocument.Open(saved).Form!["name"].Value);
        Assert.DoesNotContain("LATE-", PageTests.Reachable(saved).Text);
    }

    [Fact]
    public static void PagesOfADocumentThatWasNeverSavedCanBeImported()
    {
        // The objects of an embedded font are made when a document is saved. These two never are.
        var one = new Document();
        one.AddSection().AddParagraph("First document.");
        var two = new Document();
        two.AddSection().AddParagraph("Second document.");
        var merged = PdfDocument.Merge(one.Render(), two.Render());

        var back = PdfDocument.Open(merged.ToArray());
        Equal(2, back.Pages.Count);
        foreach (var page in back.Pages)
        {
            var fonts = page.Dictionary.GetDict("Resources")!.GetDict("Font")!;
            True(fonts.Entries.Count > 0, "the page names a font");
            foreach (var font in fonts.Entries.Values)
            {
                True(font.Resolve() is PdfDictionary, "the font is there");
                var descendant = ((PdfDictionary)font.Resolve()).GetArray("DescendantFonts")![0] as PdfDictionary;
                True(descendant?.GetDict("FontDescriptor")?.Get("FontFile2") is PdfStream, "with its font program");
            }
        }
    }

    [Fact]
    public static void AFontThatGrowsBetweenTwoImportsHasAllItsGlyphs()
    {
        var face = PdfFontFace.FromFile(Asset("DejaVuSans.ttf"));
        var source = new PdfDocument();
        source.AddPage().Graphics.DrawString("AB", new PdfFont(face, 12), PdfColor.Black, 50, 50);
        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);
        source.AddPage().Graphics.DrawString("CD", new PdfFont(face, 12), PdfColor.Black, 50, 50);
        target.ImportPages(source, 1, 1);

        var back = PdfDocument.Open(target.ToArray());
        var fonts = back.Pages.Select(page => (PdfDictionary)page.Dictionary.GetDict("Resources")!.GetDict("Font")!.Entries.Values.Single().Resolve()).ToList();
        True(ReferenceEquals(fonts[0], fonts[1]), "both pages use one copy of the font");
        string map = Encoding.ASCII.GetString(((PdfStream)fonts[0].Get("ToUnicode")!).Decode());
        foreach (char letter in "ABCD") True(map.Contains("<" + ((int)letter).ToString("X4") + ">"), "the font knows " + letter);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public static void ALinkToAPageThatIsImportedLaterFindsIt(bool opened, bool lastPageFirst)
    {
        var made = new PdfDocument();
        var pages = new[] { made.AddPage(), made.AddPage(), made.AddPage() };
        PdfRef Link(PdfPage to) => new(new PdfDictionary
        {
            ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Link"), ["Rect"] = new PdfArray(10, 10, 110, 30),
            ["Dest"] = new PdfArray(new PdfObject[] { to.Ref, new PdfName("Fit") }),
        });
        // The first and last page lead to each other, and each of them to the middle page, which is never imported.
        pages[0].Dictionary["Annots"] = Refs(Link(pages[2]), Link(pages[1]));
        pages[2].Dictionary["Annots"] = Refs(Link(pages[0]), Link(pages[1]));
        var source = PageTests.NewOrOpened(made, opened);

        var target = new PdfDocument();
        target.ImportPages(source, lastPageFirst ? 2 : 0, 1);
        target.ImportPages(source, lastPageFirst ? 0 : 2, 1);
        byte[] saved = target.ToArray();
        Equal(2, PageTests.Reachable(saved).PageObjects);
        var back = PdfDocument.Open(saved);
        for (int i = 0; i < 2; i++)
        {
            var links = back.Pages[i].Dictionary.GetArray("Annots")!;
            Equal(1, links.Count, "the link to the page that was not imported is gone");
            True(ReferenceEquals(((PdfDictionary)links.Items[0].Resolve()).GetArray("Dest")![0], back.Pages[1 - i].Dictionary), "the other leads to the other page");
        }
    }

    [Fact]
    public static async Task FieldTreesThatLoopOrRunDeepDoNotStopTheImportOrLeak()
    {
        var made = new PdfDocument();
        var first = made.AddPage();
        var second = made.AddPage();
        var text = new PdfName("Tx");
        // A field that lists itself and the field above it among its kids.
        var loopWidget = Widget(first);
        var loop = Group("loop", Refs(loopWidget), ("FT", text));
        var above = Group("above", Refs(loop));
        ((PdfDictionary)loop.Value).GetArray("Kids")!.Add(loop);
        ((PdfDictionary)loop.Value).GetArray("Kids")!.Add(above);
        // A chain of 150 fields, each beneath the one before, with a widget on each page at the bottom.
        var deepFirst = Widget(first);
        var deepSecond = Widget(second, ("TU", Text("SECRET-DEEP")));
        var chain = Group("bottom", Refs(deepFirst, deepSecond), ("FT", text), ("V", Text("DEEP-VALUE")));
        for (int i = 0; i < 150; i++) chain = Group("level" + i, Refs(chain));
        // A widget whose way up never ends.
        var endless = Widget(first);
        var ringOne = Group("SECRET-RING", Refs(endless, Widget(second, ("TU", Text("SECRET-RING-WIDGET")))));
        var ringTwo = new PdfRef(new PdfDictionary { ["T"] = Text("SECRET-RING-TWO"), ["Parent"] = ringOne });
        ((PdfDictionary)ringOne.Value)["Parent"] = ringTwo;

        first.Dictionary["Annots"] = Refs(loopWidget, deepFirst, endless);
        second.Dictionary["Annots"] = Refs(deepSecond);
        made.Catalog["AcroForm"] = new PdfDictionary { ["Fields"] = Refs(above, chain) };

        var cancel = TestContext.Current.CancellationToken;
        var work = Task.Run(() =>
        {
            var target = new PdfDocument();
            target.ImportPages(made, 0, 1);
            _ = target.Form?.Fields.Count;
            return target.ToArray();
        }, cancel);
        True(await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(120), cancel)) == work, "the import and the save finish");
        var (pageObjects, reachable) = PageTests.Reachable(await work);
        Equal(1, pageObjects);
        Assert.DoesNotContain("SECRET", reachable);
        True(reachable.Contains("DEEP-VALUE"), "the field at the bottom of the chain came with its widget on the first page");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AListKeepsAllItsOptionsWhenOneOfItsWidgetsStaysBehind(bool import)
    {
        // A list has its options beside its widgets too, but they are not one for each widget.
        var made = new PdfDocument();
        var first = made.AddPage();
        var second = made.AddPage();
        var onFirst = Widget(first);
        var list = Group("list", Refs(onFirst, Widget(second)), ("FT", new PdfName("Ch")),
            ("Opt", new PdfArray(new PdfObject[] { Text("One"), Text("Two") })));
        // And a radio group, whose values are.
        var buttonOnFirst = Widget(first, ("AS", new PdfName("Off")));
        var radio = Group("radio", Refs(buttonOnFirst, Widget(second, ("AS", new PdfName("Off")))), ("FT", new PdfName("Btn")), ("Ff", new PdfNumber(1 << 15)),
            ("Opt", new PdfArray(new PdfObject[] { Text("Stays"), Text("SECRET-OPTION") })));
        first.Dictionary["Annots"] = Refs(onFirst, buttonOnFirst);
        second.Dictionary["Annots"] = Refs((PdfRef)((PdfDictionary)list.Value).GetArray("Kids")!.Items[1], (PdfRef)((PdfDictionary)radio.Value).GetArray("Kids")!.Items[1]);
        made.Catalog["AcroForm"] = new PdfDictionary { ["Fields"] = Refs(list, radio) };

        var doc = PdfDocument.Open(made.ToArray());
        if (import)
        {
            var target = new PdfDocument();
            target.ImportPages(doc, 0, 1);
            doc = target;
        }
        else doc.RemovePage(1);
        byte[] saved = doc.ToArray();
        Assert.DoesNotContain("SECRET", PageTests.Reachable(saved).Text);
        var back = PdfDocument.Open(saved);
        string Options(string name) => string.Join("|", FieldAtTop(back, name).GetArray("Opt")!.Items.Select(item => ((PdfString)item.Resolve()).ToText()));
        Equal("One|Two", Options("list"));
        Equal("Stays", Options("radio"));
        Equal(1, FieldAtTop(back, "list").GetArray("Kids")!.Count);
        Equal(1, FieldAtTop(back, "radio").GetArray("Kids")!.Count);
    }

    [Fact]
    public static void WritingToAStringOfTheSourceAfterAnImportLeavesTheImportedPageAlone()
    {
        // A page comes over as a copy. That holds for the bytes of its strings too: whoever holds a string can
        // write to them, and by then the two documents may be in use on different threads.
        var source = new PdfDocument();
        source.AddPage().AddLink(new PdfRect(10, 10, 100, 20), "https://example.org/one");
        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);

        static PdfString Address(PdfDocument doc) =>
            (PdfString)((PdfDictionary)doc.Pages[0].Dictionary.GetArray("Annots")![0]).GetDict("A")!.Get("URI")!;
        True(!ReferenceEquals(Address(source), Address(target)), "the imported page has a string of its own");
        True(!ReferenceEquals(Address(source).Bytes, Address(target).Bytes), "with bytes of its own");
        Array.Fill(Address(source).Bytes, (byte)'x');
        Equal("https://example.org/one", Address(target).ToText(), "the link on the imported page");
    }
}
