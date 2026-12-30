using NuxPdf;
using NuxPdf.Layout;

public static class CommentSamples
{
    public static void AddComments()
    {
        #region Sample: AddComments
        // An offer to comment on. Any other PDF is opened with PdfDocument.Open("offer.pdf").
        var doc = new Document { Title = "Offer for a garden shed", Language = "en-GB" };
        doc.PageSetup.Size = new PageSize(595, 421);    // half an A4 sheet
        var section = doc.AddSection();
        section.AddHeading("Offer for a garden shed");
        section.AddParagraph("The door is one metre wide. The shed costs 8,400 euros with its base.");
        foreach (string part in new[] { "Walls and roof of larch", "A window to the south that opens", "Put up by our own people in two days" }) section.AddBullet(part);
        section.AddParagraph("The offer is good until the end of April.");
        var pdf = doc.Render();
        var page = pdf.Pages[0];

        // Where: x and y from the top left corner of the page, then the width and the height, in points.
        page.AddComment(new PdfRect(72, 104, 140, 14),
            new PdfComment(PdfCommentKind.Highlight, "Is that wide enough for the trailer?") { Author = "Eva Lindgren" });
        // A symbol that shows its text on a click. It needs no size.
        page.AddComment(new PdfRect(40, 60, 0, 0),
            new PdfComment(PdfCommentKind.Note, "Can you come on Tuesday?") { Author = "Eva Lindgren" });
        // The words of a stamp and of a text box stand on the page.
        page.AddComment(new PdfRect(380, 60, 150, 40),
            new PdfComment(PdfCommentKind.Stamp, "Approved") { Author = "Jon Birch" });

        pdf.Save("offer-with-comments.pdf");
        #endregion
    }

    public static void HighlightFoundWords()
    {
        #region Sample: HighlightFoundWords
        var pdf = PdfDocument.Open("contracts/lease.pdf");
        foreach (var page in pdf.Pages)
        {
            // Each place that was found has one area for each line it stands in: together they are one comment.
            foreach (var found in page.ReadText().Find("notice period"))
                page.AddComment(found.Areas, new PdfComment(PdfCommentKind.Highlight, "Can we make it longer?") { Author = "Eva Lindgren" });
        }
        pdf.Save("lease-with-questions.pdf");
        #endregion
    }

    public static void AnswerComments()
    {
        #region Sample: AnswerComments
        var pdf = PdfDocument.Open("offer-with-comments.pdf");
        foreach (var comment in pdf.Pages[0].Comments.Where(comment => comment.Kind == PdfCommentKind.Highlight && comment.Replies.Count == 0))
            comment.Reply("Yes, it fits.", "Jon Birch", PdfCommentStatus.Completed);
        pdf.Save("offer-answered.pdf");
        #endregion
    }

    public static void CommentAParagraph()
    {
        #region Sample: CommentAParagraph
        var doc = new Document { Title = "Report", Language = "en-GB" };
        doc.PageSetup.Size = new PageSize(595, 421);    // half an A4 sheet
        var section = doc.AddSection();
        section.AddHeading("Sales");
        section.AddParagraph("The year 2027 was better than we had planned. The shop was open for 42 days more.");
        section.AddParagraph("Sales grew in all regions but one.");
        section.AddParagraph("For next year we plan with the same prices and two more people in the shop.");

        var pdf = doc.Render();
        foreach (var box in doc.GetLayout().Boxes.Where(box => box.Text.Contains("but one")))
            pdf.Pages[box.PageNumber - 1].AddComment(box.Bounds, new PdfComment(PdfCommentKind.Rectangle, "Which one? Please name it.") { Author = "Ada Winter" });
        pdf.Save("report-with-question.pdf");
        #endregion
    }

    public static void ListComments()
    {
        #region Sample: ListComments
        var pdf = PdfDocument.Open("offer-answered.pdf");
        for (int i = 0; i < pdf.Pages.Count; i++)
        {
            foreach (var comment in pdf.Pages[i].Comments)
            {
                Console.WriteLine($"Page {i + 1}, {comment.Kind}, {comment.Author}: {comment.Text} ({comment.Status})");
                foreach (var reply in comment.Replies) Console.WriteLine($"    {reply.Author}: {reply.Text}");
            }
        }
        #endregion
    }

    public static void RemoveComments()
    {
        #region Sample: RemoveComments
        var pdf = PdfDocument.Open("offer-answered.pdf");
        foreach (var page in pdf.Pages)
            foreach (var comment in page.Comments) comment.Remove();
        pdf.Save("offer-without-comments.pdf");
        #endregion
    }
}
