using NuxPdf;
using NuxPdf.Layout;

public static class ExistingPdfSamples
{
    public static void MergeFiles()
    {
        #region Sample: MergeFiles
        var first = PdfDocument.Open("a.pdf");
        var second = PdfDocument.Open("b.pdf");

        var merged = PdfDocument.Merge(first, second);
        merged.Save("merged.pdf");
        #endregion
    }

    public static void MergeDocumentsYouJustMade()
    {
        #region Sample: MergeDocumentsYouJustMade
        // One document for each student, and one file that holds them all.
        var all = new PdfDocument();
        foreach (string student in new[] { "Ada", "Grace", "Linus" })
        {
            var doc = new Document { Title = "Advising form" };
            doc.AddSection().AddHeading($"Advising form for {student}");

            // Nothing has to be saved first.
            all.ImportPages(doc.Render());
        }

        all.Info.Title = "Advising forms";
        all.Save("advising-forms.pdf");
        #endregion
    }

    public static void BuildInParallelAndMerge()
    {
        #region Sample: BuildInParallelAndMerge
        string[] members = { "Ada", "Grace", "Linus", "Mary" };

        // Each letter is a document of its own, so each can be made on another thread.
        var letters = new PdfDocument[members.Length];
        Parallel.For(0, members.Length, i =>
        {
            var doc = new Document { Title = "Membership letter" };
            doc.AddSection().AddHeading($"Letter to {members[i]}");
            // A place for each: which letter is ready first makes no difference.
            letters[i] = doc.Render();
        });

        // One thread merges them, after all of them are done.
        var all = PdfDocument.Merge(letters);
        all.Info.Title = "Membership letters";
        all.Save("letters.pdf");
        #endregion
    }

    public static void TakePagesOut()
    {
        #region Sample: TakePagesOut
        var source = PdfDocument.Open("a.pdf");

        // The second and third pages, as a file of their own.
        // Pages are counted from 0.
        var part = new PdfDocument();
        part.ImportPages(source, start: 1, count: 2);
        part.Save("pages-2-and-3.pdf");

        // One file for each page.
        for (int i = 0; i < source.Pages.Count; i++)
        {
            var single = new PdfDocument();
            single.ImportPages(source, start: i, count: 1);
            single.Save($"page-{i + 1}.pdf");
        }
        #endregion
    }

    public static void RemoveAndMovePages()
    {
        #region Sample: RemoveAndMovePages
        var pdf = PdfDocument.Open("a.pdf");

        // The first page. It is not written to the saved file.
        pdf.RemovePage(0);

        // What is now the second page becomes the first.
        pdf.MovePage(from: 1, to: 0);

        pdf.Save("rearranged.pdf");
        #endregion
    }

    public static void AddBookmarks()
    {
        #region Sample: AddBookmarks
        var pdf = PdfDocument.Open("chapters.pdf");
        var last = pdf.Pages[^1];

        pdf.Outline.Add("Notes", last);
        pdf.Outline.Items[1].Add("Section 2.1", last, 200);

        pdf.Save("more-bookmarks.pdf");
        #endregion
    }

    public static void AddANewPage()
    {
        #region Sample: AddANewPage
        var pdf = PdfDocument.Open("chapters.pdf");

        var doc = new Document();
        var section = doc.AddSection();
        section.AddHeading("Changes");
        section.AddParagraph("Chapter 2 was written anew in March 2027.");

        // The new pages come last. ImportPages returns them, for a bookmark for example.
        var added = pdf.ImportPages(doc.Render());
        pdf.Outline.Add("Changes", added[0]);

        pdf.Save("chapters-and-changes.pdf");
        #endregion
    }

    public static void ListTheBookmarks()
    {
        #region Sample: ListTheBookmarks
        var pdf = PdfDocument.Open("chapters.pdf");

        // The number of each page, counted from 1.
        var numberOf = new Dictionary<PdfPage, int>();
        foreach (var page in pdf.Pages) numberOf[page] = numberOf.Count + 1;

        List(pdf.Outline.Items, "");

        void List(IEnumerable<PdfOutlineItem> items, string indent)
        {
            foreach (var item in items)
            {
                string where = item.Page is null ? "no page" : $"page {numberOf[item.Page]}";
                Console.WriteLine($"{indent}{item.Title}: {where}");
                List(item.Children, indent + "    ");
            }
        }
        #endregion
    }

    public static void StampACorner()
    {
        #region Sample: StampACorner
        var pdf = PdfDocument.Open("a.pdf");
        var font = new PdfFont(PdfFontFamily.Arimo.Bold, 12);
        double edge = PdfUnit.Mm(10);

        foreach (var page in pdf.Pages)
        {
            using var layer = page.CreateGraphics(PdfContentLayer.Over);
            // A box as wide as the page less the edges, with the text at its top and right.
            var box = new PdfRect(edge, edge, page.Width - 2 * edge, font.LineHeight);
            layer.DrawText("Copy for the archive", font, PdfColor.Red, box, TextAlignment.Right);
        }

        pdf.Save("stamped-corner.pdf");
        #endregion
    }

    public static void StampEveryPage()
    {
        #region Sample: StampEveryPage
        var pdf = PdfDocument.Open("a.pdf");
        var font = new PdfFont(PdfFontFamily.Arimo.Bold, 72);

        foreach (var page in pdf.Pages)
        {
            // Over what is on the page. PdfContentLayer.Under draws behind it.
            using var layer = page.CreateGraphics(PdfContentLayer.Over);
            layer.SetOpacity(0.2);

            // Turned around the middle of the page.
            double centerX = page.Width / 2, centerY = page.Height / 2;
            layer.Rotate(-30, centerX, centerY);

            double width = layer.MeasureString("DRAFT", font).Width;
            layer.DrawString("DRAFT", font, PdfColor.Red, centerX - width / 2, centerY);
        }

        pdf.Save("stamped.pdf");
        #endregion
    }

    public static void OpenChangeAndMerge()
    {
        #region Sample: OpenChangeAndMerge
        var report = PdfDocument.Open("a.pdf");
        // Pages are counted from 0. The page is not in the saved file.
        report.RemovePage(0);

        // Drawn over what is on the page, in points from its top-left corner.
        using (var layer = report.Pages[0].CreateGraphics(PdfContentLayer.Over))
        {
            layer.DrawString("DRAFT", new PdfFont(PdfFontFamily.Arimo.Bold, 48), PdfColor.Red, 72, 60);
        }

        var merged = PdfDocument.Merge(report, PdfDocument.Open("b.pdf"));
        merged.Save("draft-and-b.pdf");
        #endregion
    }

    public static void KeepBookmarksWhenMerging()
    {
        #region Sample: KeepBookmarksWhenMerging
        var merged = new PdfDocument();
        foreach (string name in new[] { "chapters.pdf", "a.pdf" })
        {
            var file = PdfDocument.Open(name);
            var copies = merged.ImportPages(file);
            var copyOf = new Dictionary<PdfPage, PdfPage>();
            for (int i = 0; i < copies.Count; i++) copyOf[file.Pages[i]] = copies[i];

            // A bookmark leads to a page of its own document, so each one is made anew for the copy of its page.
            void Copy(IEnumerable<PdfOutlineItem> from, ICollection<PdfOutlineItem> to)
            {
                foreach (PdfOutlineItem item in from)
                {
                    // No page: the target is given by name, or is not in this file. What is beneath it moves up.
                    if (item.Page is null) { Copy(item.Children, to); continue; }
                    var copy = new PdfOutlineItem(item.Title, copyOf[item.Page], item.Top) { Expanded = item.Expanded };
                    to.Add(copy);
                    Copy(item.Children, copy.Children);
                }
            }
            Copy(file.Outline.Items, merged.Outline.Items);
        }
        merged.Save("merged-with-bookmarks.pdf");
        #endregion
    }
}
