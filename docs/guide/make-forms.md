---
title: Make PDF forms
description: Make a form that people fill in on screen, with text fields, check boxes, radio buttons, drop-downs and places to sign: in text, in a table or at a fixed place.
order: 95
---

# Make PDF forms

A form that people fill in on screen, in Adobe Reader, a browser or any other viewer that can do it. To fill in a form that is there,
or to read what was filled in, see [Fill in PDF forms](forms.md).

You can ask an assistant for it: "Make a PDF form to apply for membership in our rowing club: name, address, country, the kind of
membership, and a box for the rules." It needs no more than that. Say which fields have to be filled in, and what is done with the form.

## A form to fill in

```csharp sample=AFormToFillIn
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Application for membership", Language = "en" };
var section = doc.AddSection();
section.AddHeading("Application for membership");
section.AddParagraph("Fill in the form, save it and send it to office@example.org. Fields marked * are needed.");

// Each has its label above it and is as wide as the text.
section.AddTextField("name", "Name *").IsRequired = true;
section.AddTextField("address", "Address").Lines = 3;
section.AddDropDown("country", ["France", "Ireland", "Spain"], "Country").Value = "Ireland";

// In a line of text. The buttons of one name are a group, of which one can be chosen.
section.AddParagraph("Membership:  ")
    .AddRadioButton("kind", "single", isChecked: true).AddText("Single   ")
    .AddRadioButton("kind", "family").AddText("Family");
section.AddParagraph("From: ")
    .AddField(new TextField("from") { Width = 80, MaxLength = 10, Description = "From, as day.month.year" })
    .AddText("  Paid by: ")
    .AddDropDown("paid-by", ["Bank transfer", "Card"]);

section.AddCheckBox("rules", "I have read the rules of the club. *").IsRequired = true;
doc.Save("application.pdf");

foreach (var warning in doc.Warnings) Console.WriteLine(warning);
```

- `AddTextField`, `AddCheckBox`, `AddRadioButton` and `AddDropDown` of a section put the field between the paragraphs and return it, so
  that one property can be set in the same line. The label is above a text field and a drop-down, and beside a check box and a radio button.
  They are there for a cell, a header, a footer and the `Content` of a text frame too.
- The same names after `AddParagraph` put the field in the line of text and return the paragraph. A text field or a drop-down
  without a `width` takes what is left of the line, and several share it. For more than a width, use `AddField` with an object of your own.
- **The name** is what a program finds the value by. It is not shown on the page. Upper and lower case differ, and a dot makes a group, such as `address.city`.
- `Lines = 3` makes a text field of three lines, in which the Enter key starts a new one
  ([with Thai in it, Adobe Reader may show such a field empty](forms.md#names-in-japanese-thai-and-other-scripts)). `MaxLength` is the greatest number of
  characters. `Value` is what the field starts with, `IsChecked` for a check box and a radio button.
- `IsReadOnly = true` keeps people from changing a field. A program still can.
- `IsRequired = true` tells the viewer that the field has to be filled in. Many show such a field with a red border. Nothing on the page says it: put a star in the label.
- A field is never divided between two pages, and its label stays with it.

## Take a choice back

Nobody can clear a drop-down that has only choices. So a drop-down that is not `IsRequired` gets an empty entry, the first of its
list, and one that is required gets none.

- `field.Options` of a file that was opened has that empty entry as its first. `Options` of the `DropDown` stays what you gave.
- Where your options have an empty text already, it stays where you put it, and no other is added. That goes for a required one too.
- Either starts empty while its `Value` is `""` or `null`. Any other `Value` has to be one of the options.
- A radio button that was chosen cannot be cleared by a click, but only by choosing another. Where no answer is an answer, give the group a button for it.

## Fields in a table

```csharp sample=FieldsInATable
using NuxPdf;
using NuxPdf.Layout;

(string Key, string Text)[] questions =
[
    ("smoke", "Do you smoke?"), ("swim", "Can you swim?"), ("drive", "Do you drive?"), ("allergy", "Do you have an allergy?"),
    ("medicine", "Do you take medicine?"), ("course", "Is this your first course?"), ("boat", "Do you have a boat of your own?"), ("photo", "May we show photos of you?"),
];

var doc = new Document { Title = "Questions", Language = "en" };
var section = doc.AddSection();
section.AddHeading("Before the course");
var table = section.AddTable();
table.AddColumn();
table.AddColumn(60, TextAlignment.Center);
table.AddColumn(60, TextAlignment.Center);
table.AddColumn(160);
table.AddHeaderRow("Question", "Yes", "No", "Remark");

foreach (var (key, text) in questions)
{
    var row = table.AddRow(text);
    // Nothing stands beside a field in a cell, so each says to a screen reader what it is.
    // The dot makes a group of the fields of a question: smoke.answer and smoke.remark.
    row.AddCell().Add(new RadioButton(key + ".answer", "yes") { Description = text + " Yes" });
    row.AddCell().Add(new RadioButton(key + ".answer", "no") { Description = text + " No" });
    row.AddCell().Add(new TextField(key + ".remark") { MaxLength = 40, Description = text + " Remark" });
}
doc.Save("questions.pdf");
```

- A field in a cell is as wide as the cell, and follows the alignment of the column.
- `Description` is what a screen reader says, and what many viewers show when the mouse is over the field. Without one it is the `Label`, then the text
  beside the field in its line, and then the name. A tab or two spaces divide the text of one field from that of the next.
- Radio buttons of one name are one group wherever they are, in the cells of a row or on several pages.
- **What a screen reader calls the group** is the text before the first of its buttons in the same line of text: `Membership` in
  the first sample. Where no text is before them, as in the cells above, between the paragraphs and at a fixed place, it is the name of the field.
  So give the group a name that says something, such as `smoke.answer`. The `Description` or the `Label` of a button is for that button alone.

## A field at a fixed place

```csharp sample=AFieldOnAPageOfAFile
using NuxPdf;
using NuxPdf.Layout;

var pdf = PdfDocument.Open("contract.pdf");
var page = pdf.Pages[^1];

// In points from the top left corner of the page: 72 from the left, 600 down, 200 wide, 20 high.
page.AddField(new PdfRect(72, 600, 200, 20), new TextField("customer.number") { MaxLength = 12, Label = "Customer number" });
page.AddField(new PdfRect(72, 630, 14, 14), new CheckBox("customer.agrees") { Label = "The customer agrees" });

// The fields are in the form at once, and can be set as those of any other file.
pdf.Form["customer.number"].SetValue("2027-0113");
pdf.Save("contract-to-fill-in.pdf");
```

- `page.AddField` takes any page, of a new document or of a file that was opened. The label is not drawn there: a screen reader says it.
- It throws `InvalidOperationException` where the form has a field of that name. To show one field in several places, add the same object again.
- A file with tags of its own keeps them, and the new field gets none. In a document made by NuxPdf it has one.
- A file that was opened without its owner password cannot be saved with new fields, unless it opens without a password and
  [permits](password-protection.md#a-file-that-opens-without-a-password) `Modify` and `Annotate`.

## A place to sign

`section.AddSignatureField("tenant", "Signature of the tenant").Width = 240;` makes an empty field for a signature with a certificate. `page.AddField(area, new SignatureField("tenant"))`
puts one at a fixed place. NuxPdf itself signs nothing: [Sign PDFs](signing.md#places-for-others-to-sign-and-a-time-stamp) has the whole way, from the form to two signatures.

- Nobody can write in it with a finger or a mouse. For a signature by pen, draw a line.
- Make and fill in all fields before the first signature. Saving the file afterwards breaks it.
- One signature has one place: a second field of the same name is refused, and so is the same object at a second place, such as in a header.

## The look

- Text is typed in the font, the size and the color of the text around the field, or in those of the field's `TextStyle`. The height of the field
  follows the size. At a fixed place it is Arimo at 10 points.
- `Border` is a pen and `Background` a color, and `null` leaves either out. Leave the border 1 point wide or more: Chrome does not show a
  thinner one. The colors in a viewer can differ: Chrome and Firefox tint fields so that people see them.
- The font is put into the file with all letters of Western Europe, so that people can type with it. For Arimo that is about 27 KB, once for the
  document, and as much again for each other style that fields have, such as bold or italic. A font that cannot be used so is replaced by
  Arimo: an OpenType font with outlines in CFF, a font of symbols, and one whose license does not allow to embed it for editing. Helvetica,
  Times and Courier are not embedded.
- A letter outside Western Europe that people type, such as `Ł` or `Я`, is shown in a font of the viewer.
- The text a field starts with is drawn in its font. Where that lacks a character, it is drawn in the first of the fonts given with `WithFallback` that has all of the text, then
  in Arimo, or in several of them. For values you set later, give the form a font: [`pdf.Form.Font`](forms.md#names-in-japanese-thai-and-other-scripts).

## Names that are there twice

A form has one field for a name. Two objects with one name are one field that shows in two places: what is typed into one shows in both. In a
loop that is easily a mistake, so `doc.Warnings` has a warning of the kind `DuplicateFieldName` for it, with the name and the pages.

- One object that is in several places gives no warning. That is the way to have a name on every page: put the field into the header.
- Two fields that cannot be one, such as a text field and a check box, throw `InvalidOperationException` when the document is saved.

## What a program does with the form

The form is a form like any other, also before it is saved: `doc.Render()` gives the `PdfDocument`, and its `Form` has the fields.
[Fill in PDF forms](forms.md) shows how to fill it in, read it and flatten it. A flattened drop-down has no arrow any more. `SaveRtf` writes the value of a field, or a line to write on.

## When something goes wrong

| What you did | What you get | What to do |
| --- | --- | --- |
| `new TextField("")`, a name such as `"address."`, or one of more than 32 parts | `ArgumentException` | Give each part of the name at least one character, and make fewer groups in one another. |
| `new RadioButton("kind", "Off")` | `ArgumentException` | `Off` stands for a button that is not chosen. Use another value, such as `"none"`. |
| A `Value` that is none of the `Options`, or longer than `MaxLength` | `InvalidOperationException` when the document is saved or rendered, with the name of the field | Give a value that the field allows. |
| A drop-down without `Options` | `InvalidOperationException` when the document is saved or rendered | Give it the texts to choose from, or leave the field out. |
| Two radio buttons of one name with `IsChecked = true` | `InvalidOperationException` when the document is saved or rendered | Set it on one of them. |
| A field `address` and a field `address.city` | `InvalidOperationException` when the document is saved or rendered | `address` is a group then. Give the field another name, such as `address.street`. |
| A `Value` with no room in its field, or with characters that neither its font, a fallback font nor a built-in font has | No exception: `doc.Warnings` has a warning of the kind `ContentClipped`, with the name of the field | Make the field wider, give it more `Lines`, or set a shorter value. |
| A field that is higher than the room in its text frame, or that starts beneath the paper | It is made lower where it can be; where not, `doc.Warnings` has a warning of the kind `ContentClipped` with its name | Give it a smaller text or fewer `Lines`, or put the frame higher. |
| A field with no room at all: a `Width` of 0, or beneath what is cut off in a row of an exact height | No exception: the field is left out, and `doc.Warnings` has a warning of the kind `ContentClipped` with its name | Give it a width, or make the row higher. |

## Not supported

- Lists of which several rows show, drop-downs that take a text of one's own, and buttons that do something, such as "Send".
- Fields for a password, a date or a number. A viewer checks nothing but the greatest length.
- Scripts and calculations.
- Changing the look of a field that is in a file already.
