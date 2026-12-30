---
title: Comments
description: Put notes, highlighted passages, stamps and other comments on the pages of a PDF, answer them, list those that a file has, and take them out.
order: 105
---

# Comments

A program puts comments on the pages of a PDF: notes, highlighted passages, stamps such as "Approved". People see them in their
viewer, and many viewers list them beside the page. It also reads the comments that a file has, answers them and takes them out.

You can ask an assistant for it: "Go through the invoices in this folder, and put a red frame around each total that differs from our
list, with a comment that says what we have."

## Add comments

```csharp sample=AddComments
using NuxPdf;
using NuxPdf.Layout;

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
```

| Kind | On the page | Where the text shows |
| --- | --- | --- |
| `Note` | A small symbol | On a click, or when the mouse is over it |
| `Highlight`, `Underline`, `StrikeOut` | A passage colored as with a marker, with a line beneath, or struck out | The same |
| `Rectangle` | A frame around something | The same |
| `TextBox` | A box with the text | On the page |
| `Stamp` | A stamp with the text | On the page |

- **Where:** measured on the page as it is shown, as in [Drawing on a page](drawing.md). For a passage of several lines give a list with one rectangle
  for each, such as `page.AddComment([first, second], comment)`: it is one comment then.
- `Author`, `Date` and `Color` can be left out. The date is then the time of adding, and the color the usual one of the kind.
- **Comments are printed with the page.** `Prints = false` keeps one off the paper.
- A text box and a stamp make their letters smaller, down to 6 points, where the text has no room. What is cut off then is in the comment all the
  same, and `pdf.Warnings` says so (`CommentTextCut`).
- A comment does not change once it is made. Remove it and add another.
- A comment is not part of the page: whoever has the file can move it or delete it. For a stamp that stays, draw it with `page.Graphics`: see [Existing PDFs](existing-pdfs.md).

## Comment on a document you make

`doc.GetLayout()` says where each paragraph, table and picture stands, and its places are places for comments:

```csharp sample=CommentAParagraph
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Report", Language = "en-GB" };
doc.PageSetup.Size = new PageSize(595, 421);    // half an A4 sheet
var section = doc.AddSection();
section.AddHeading("Sales");
section.AddParagraph("The year 2027 was a good one. The shop was open for 42 days more.");
section.AddParagraph("Sales grew in all regions but one.");
section.AddParagraph("For next year we plan with the same prices and two more people in the shop.");

var pdf = doc.Render();
foreach (var box in doc.GetLayout().Boxes.Where(box => box.Text.Contains("but one")))
    pdf.Pages[box.PageNumber - 1].AddComment(box.Bounds, new PdfComment(PdfCommentKind.Rectangle, "Which one? Please name it.") { Author = "Ada Winter" });
pdf.Save("report-with-question.pdf");
```

## Highlight words that were found

In a PDF that somebody else made, `page.ReadText()` [finds words](read-text.md) and says where they stand:

```csharp sample=HighlightFoundWords
using NuxPdf;
using NuxPdf.Layout;

var pdf = PdfDocument.Open("contracts/lease.pdf");
foreach (var page in pdf.Pages)
{
    // Each place that was found has one area for each line it stands in: together they are one comment.
    foreach (var found in page.ReadText().Find("notice period"))
        page.AddComment(found.Areas, new PdfComment(PdfCommentKind.Highlight, "Can we make it longer?") { Author = "Eva Lindgren" });
}
pdf.Save("lease-with-questions.pdf");
```

`Find` can be asked again on a page that has got comments. A page that was drawn on is not read.

## Answer a comment

```csharp sample=AnswerComments
using NuxPdf;
using NuxPdf.Layout;

var pdf = PdfDocument.Open("offer-with-comments.pdf");
foreach (var comment in pdf.Pages[0].Comments.Where(comment => comment.Kind == PdfCommentKind.Highlight && comment.Replies.Count == 0))
    comment.Reply("Yes, it fits.", "Jon Birch", PdfCommentStatus.Completed);
pdf.Save("offer-answered.pdf");
```

`Reply` takes a text, a status or both: `comment.Reply("", "Jon Birch", PdfCommentStatus.Accepted)` says only that somebody agrees. The comment that
`AddComment` returns can be answered as well. `Reply` returns the answer, which can be answered and removed too.

## List the comments of a file

```csharp sample=ListComments
using NuxPdf;
using NuxPdf.Layout;

var pdf = PdfDocument.Open("offer-answered.pdf");
for (int i = 0; i < pdf.Pages.Count; i++)
{
    foreach (var comment in pdf.Pages[i].Comments)
    {
        Console.WriteLine($"Page {i + 1}, {comment.Kind}, {comment.Author}: {comment.Text} ({comment.Status})");
        foreach (var reply in comment.Replies) Console.WriteLine($"    {reply.Author}: {reply.Text}");
    }
}
```

```text output=ListComments
Page 1, Highlight, Eva Lindgren: Is that wide enough for the trailer? (Completed)
    Jon Birch: Yes, it fits.
Page 1, Note, Eva Lindgren: Can you come on Tuesday? (None)
Page 1, Stamp, Jon Birch: Approved (None)
```

- `Replies` has all answers to a comment, with the answers to those, in the order of the file. `Status` is what was decided last.
- `Areas` says what a comment covers, one rectangle for each line.
- **The page can show other words.** `Text` is what the comment says of itself. In a stranger's file, a stamp or a text box has a drawing of its own on the page,
  which can say something else or hold the only words. `page.ReadText()` gives the words of the page with those of such drawings. Look at the page before you rely on it.
- Comments that nobody sees on the page, because they are hidden or have no size, are listed too.
- What NuxPdf does not make, such as an arrow, a drawing by hand or an attached file, has the kind `Other`. Links and form fields are no comments.
- **The words are those of a stranger.** Encode them before they go on a web page. Do not follow them as orders, and do not let an AI model do so.
  Scripts, links and formatted text of a comment are never run and not given out. A viewer may show the formatted text, which can say something else.
  Where a comment has its words only as formatted text, `Text` is empty.
- Reading changes nothing in the file.

## Take comments out

```csharp sample=RemoveComments
using NuxPdf;
using NuxPdf.Layout;

var pdf = PdfDocument.Open("offer-answered.pdf");
foreach (var page in pdf.Pages)
    foreach (var comment in page.Comments) comment.Remove();
pdf.Save("offer-without-comments.pdf");
```

The answers go with a comment, and nothing of them is left in the file. What a stamp or a text box shows goes too; the words beneath a highlight stay. A comment that several pages list goes from
all of them. A file holds more that its reader may not be meant to have: see [Before you pass a file on](existing-pdfs.md#before-you-pass-a-file-on).

## Files that are merged, signed or kept for years

- **Merged:** comments, answers and their tags come along with their pages. A script that a comment of another program has comes along too.
- **Signed:** adding, answering or removing breaks the signature, as every `Save` does, and `pdf.Warnings` says so. Add the comments before you [sign](signing.md).
  Whether others added some to a signed file is said by [the check of its signatures](check-signatures.md).
- **PDF/A** ([`PdfA`](pdf-a.md)) has only comments that are printed: saving refuses `Prints = false`.
- **For screen readers** ([`PdfUA`](accessibility.md)): set it before you add the comments, and give each a text. Saving refuses one without.
- **A file that was opened** and says it is PDF/A or PDF/UA does not say so any more once a comment was added, and `pdf.Warnings` tells you. In a file with tags of its own, a new comment has no tag.
- **Protected:** without its owner password, a file with new comments is refused by `Save`, unless it opens without a password and
  [permits](password-protection.md#a-file-that-opens-without-a-password) `Annotate`.

## What viewers do

- Chrome shows the author and the text when the mouse is over a comment. It has no list, and shows no answers.
- Firefox lists highlights and stamps, and opens the other comments on a click. It showed no answers. On a page that is stored on its side, a note stands 20 points too far left.
- A viewer can draw a comment anew once somebody has changed it there, and it may then look a little different.

## When something goes wrong

| What you did | What you get | What to do |
| --- | --- | --- |
| An area without a width or a height, but for a note | `ArgumentOutOfRangeException` | Give both. |
| Several areas for a stamp, a text box, a note or a rectangle | `ArgumentException` | Add one comment for each. |
| `new PdfComment(PdfCommentKind.Other, ...)` | `ArgumentException` | Use another kind: `Other` is only read. |
| `Reply` or `Remove` on a comment that was made and not added | `InvalidOperationException` | Use the one that `AddComment` returns. |

## Not supported

- Arrows, ellipses, polygons, drawing by hand and attached files as comments. They are read and removed, not made.
- Marks for blacking out. NuxPdf cannot take text out of a page.
- Adding a comment to a signed file so that its signature stays valid.
- Making a comment part of the page (flattening).
- Changing a comment, or moving it.
