---
title: Fill in PDF forms
description: List the fields of a PDF form, fill in text fields, check boxes and radio buttons, and flatten the form so it can no longer be changed.
order: 100
---

# Fill in PDF forms

This page is about a form that is there. To make one, see [Make PDF forms](make-forms.md).

## See what fields a form has

```csharp sample=ListTheFields
using NuxPdf;

var pdf = PdfDocument.Open("form.pdf");
if (pdf.Form.Fields.Count == 0)
{
    Console.WriteLine("This PDF has no form.");
    return;
}

foreach (var field in pdf.Form.Fields)
{
    Console.WriteLine($"{field.Name} ({field.Type}) = \"{field.Value}\"");

    // A check box or a group of radio buttons can take one of these values.
    if (field.States.Count > 0)
    {
        Console.WriteLine("    can be: " + string.Join(", ", field.States));
    }
    // So can a drop-down or a list.
    if (field.Options.Count > 0)
    {
        Console.WriteLine("    can be: " + string.Join(", ", field.Options));
    }
    // A text field may take so many characters and no more.
    if (field.MaxLength is { } most)
    {
        Console.WriteLine($"    {most} characters at most");
    }
}
```

For a form with a text field, a check box and a group of two radio buttons, it prints:

```text output=ListTheFields
name (Text) = ""
    100 characters at most
agree (CheckBox) = "Off"
    can be: Yes
color (RadioGroup) = ""
    can be: red, blue
```

## Fill in a form

```csharp sample=FillInAForm
using NuxPdf;

var pdf = PdfDocument.Open("form.pdf");

// A text field.
pdf.Form["name"].SetValue("Rosa Winter");
// A check box.
pdf.Form["agree"].SetChecked(true);
// A group of radio buttons: the name of one of its options.
pdf.Form["color"].SetValue("blue");

pdf.Save("filled.pdf");
```

- For a form filled in from an object of your own, whose names differ from those of the fields, see
  [Describe your PDF](describe-your-pdf.md#a-form-filled-in-from-an-object).
- `pdf.Form` is there for every PDF. One without a form has no `pdf.Form.Fields`.
- `pdf.Form["name"]` throws `KeyNotFoundException` when there is no field of that name.
  `pdf.Form.FindField("name")` gives `null` instead.
- A field inside a group has the names joined by dots, such as `address.city`. `field.Name` gives the
  whole name.
- `SetValue` sets the text of a text field, picks an option of a list or a drop-down by its value (one of
  `field.Options`), or picks one of the options of a group of radio buttons. `SetChecked` checks or clears a check box.
- `SetValue` draws the text of a text field, a drop-down or a list in the field's own font when it is
  certain to come out right. Where the font cannot write the value, such as `Łukasz` or `Γιώργος` in
  most forms, it draws it in a built-in font: see
  [A value the font cannot write](#a-value-the-font-cannot-write).
- A field can stand in several places, on one page or on many. Each place is drawn with the font, the
  size and the colour (`/DA`) and the alignment (`/Q`) it has of its own. Where it has none, or its `/DA`
  sets no font, it is drawn with those of the field or the form. A size of 0 is chosen for each place by its own rectangle. Where the value cannot
  be drawn in one place, that place is left to the viewer and the others are drawn.
- A password field is never drawn, by `SetValue` or by `Flatten()`: it shows its background and its
  border. A password is never part of an error message either.
- `field.Type`, `field.Value`, `field.IsChecked`, `field.IsReadOnly` and `field.States` tell you what
  a field is and holds. `field.Value` is `null` for a list in which several options are chosen.
  Those are in `/V` of `field.Dictionary`, a [low-level object](existing-pdfs.md#good-to-know).
- `field.States` is for check boxes and radio buttons. `field.Options` is the same for a drop-down and a list, and
  `field.MaxLength` is the greatest length of a text field: see
  [Options of a drop-down, and the greatest length](#options-of-a-drop-down-and-the-greatest-length).
- Some forms call the options of a button `0`, `1` and so on, and keep the readable names apart
  (`/Opt` too). `field.States` and `field.Value` have the numbers there. `SetValue` takes the number, and the readable
  name too, such as `ja`, where it is certain which button has it. Where a readable name is a number too, as in a form
  whose option `0` reads `1`, `SetValue("1")` sets the option called `1`. The message of the exception for a name that
  the field does not have lists both.
- Some forms with an `ä` in the name of an option do not store the name as UTF-8. `field.States` has the `ä`, and
  `SetValue` takes the name as you type it. Where a form has two options whose names read the same, pass the text from
  `field.States`, as in `SetValue(field.States[0])`. Earlier versions gave such names in `field.States` and `field.Value`
  with other characters in place of the `ä`: `SetValue` still takes those.
- A file can have two or more fields of one name, where a name is for one field. To a viewer those of
  one type are one field, and so they are here: `pdf.Form.Fields` has the field once, `field.Value` is the
  value of the first of them, and `SetValue` or `SetChecked` sets every one. A text field, a drop-down
  or a list of that name then holds the new value in every place. Fields of one name and different
  types stay apart, and `pdf.Form["name"]` gives the first. `pdf.Warnings` says so, with the name: see
  [A form with a fault](#a-form-with-a-fault).
- Check boxes of one name can each have their own name for "on", such as `Yes` and `On`.
  `SetChecked(true)` switches every one of them on, each with its own name for it, and
  `SetChecked(false)` or `SetValue("Off")` switches every one off, so what the file stores for a box is
  what the box shows. `SetValue("On")` throws `PdfNotSupportedException` and changes nothing when one of
  the fields of that name has a box or radio button called `On` and another has boxes or radio
  buttons of which none is: the page could not show that value in every place. This is for several fields of one name. Where one
  field has boxes with different names for "on", `SetChecked(true)` switches the first on, and `SetValue`
  the one you name.

## Options of a drop-down, and the greatest length

```csharp sample=OptionsAndGreatestLength
using NuxPdf;

var pdf = PdfDocument.Open("order-form.pdf");

foreach (var field in pdf.Form.Fields)
{
    if (field.Options.Count > 0) Console.WriteLine($"{field.Name} takes one of: {string.Join(", ", field.Options)}");
    if (field.MaxLength is { } most) Console.WriteLine($"{field.Name} takes {most} characters at most");
}

// The page shows "Germany", which is the text of this option.
pdf.Form["country"].SetValue("DE");
pdf.Form["address.postcode"].SetValue("10115");

// A value that the form does not allow would be among these, and so is what was repaired in a damaged file.
foreach (var warning in pdf.Warnings) Console.WriteLine(warning.Message);
pdf.Save("order.pdf");
```

For a form with a drop-down, a list and a text field of five characters, it prints:

```text output=OptionsAndGreatestLength
country takes one of: DE, FR
size takes one of: Small, Large
address.postcode takes 5 characters at most
```

- `field.Options` has the values that a drop-down or a list can be set to, in the order of the form. It is
  empty for every other field, and for a list to which the file gives no options.
- An option can show a text that is not its value, such as `Germany` for `DE`. `field.Options` has the value.
  `SetValue` takes it, `field.Value` gives it back, and the page shows the text.
- The text alone is in `/Opt` of `field.Dictionary`, or of a parent: such an option is an array of value and
  text there. That is a [low-level object](existing-pdfs.md#good-to-know).
- `field.MaxLength` is the greatest number of characters of a text field, and `null` where the form sets none. A
  line end is one character, and so is an emoji that .NET writes as two `char`.
- `SetValue` stores a value that the form does not allow, and `pdf.Warnings` has a warning of the kind
  `FieldValueNotAllowed`, with the name of the field and never with the value. It is given for a value that is none
  of the options, and for one that is longer than `field.MaxLength`. A person could not enter such a value in a viewer.
- The warning goes when the field is set to a value that is allowed. An empty value always is. A drop-down that can be typed
  in takes any value. So does a field without options in the file, or with one that is not text: that may be the value.
- It is given when a value is set. For a value that another program left in the file there is none.
- An option can have an empty value, for "no choice". Setting it empties the field, and the page shows nothing.

## Where a field stands, its size of text and a greater length

NuxPdf has no property for these. This program finds them, and changes the last two, with
[low-level objects](existing-pdfs.md#good-to-know), which can change in any version:

```csharp sample=WhereAFieldStands
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Objects;

#pragma warning disable NUXPDF001
var pdf = PdfDocument.Open("two-places.pdf");
var field = pdf.Form["reference"];

// A greater greatest length.
field.Dictionary["MaxLen"] = new PdfNumber(20);

// A field in one place is that place itself. One in several has a dictionary for each beneath it.
var kids = field.Dictionary.GetArray("Kids");
foreach (var place in kids is null ? [field.Dictionary] : kids.Select(kid => kid.Resolve()).OfType<PdfDictionary>())
{
    int number = pdf.Pages.ToList().FindIndex(page =>
        page.Dictionary.GetArray("Annots")?.Any(item => ReferenceEquals(item.Resolve(), place)) ?? false);
    if (number < 0 || place.GetArray("Rect") is not { Count: 4 } rect) continue;
    var area = AsShown(pdf.Pages[number], rect);
    Console.WriteLine(FormattableString.Invariant(
        $"page {number + 1}: {area.X:0} from the left, {area.Y:0} from the top, {area.Width:0} wide, {area.Height:0} high"));

    // The font, its size and its color are one text, of the place, of what is above it, or of the form.
    string? style = null;
    for (var at = place; at is not null && style is null; at = at.GetDict("Parent")) style = at.GetText("DA");
    style ??= pdf.Catalog.GetDict("AcroForm")!.GetText("DA");
    // Another size, here 8 points. With 0 the text gets a size that fits its place.
    if (style is not null) place.SetText("DA", Regex.Replace(style, @"\S+(?=\s+Tf\b)", "8"));
}

// After the changes, so that the value is drawn by them.
field.SetValue("2027-0001-A");
pdf.Save("two-places-filled.pdf");

// A rectangle of the file, in points from the top left corner of the page as it is shown.
static PdfRect AsShown(PdfPage page, PdfArray rect)
{
    var paper = page.Dictionary.GetArray("MediaBox")!;
    var crop = page.Dictionary.GetArray("CropBox") ?? paper;
    double Low(PdfArray box, int at) => Math.Min(box.Number(at), box.Number(at + 2));
    double High(PdfArray box, int at) => Math.Max(box.Number(at), box.Number(at + 2));
    // How far the rectangle is from each edge of what is shown of the page.
    double left = Low(rect, 0) - Math.Max(Low(paper, 0), Low(crop, 0)), right = Math.Min(High(paper, 0), High(crop, 0)) - High(rect, 0);
    double bottom = Low(rect, 1) - Math.Max(Low(paper, 1), Low(crop, 1)), top = Math.Min(High(paper, 1), High(crop, 1)) - High(rect, 1);
    double width = High(rect, 0) - Low(rect, 0), height = High(rect, 1) - Low(rect, 1);
    return page.Rotation switch
    {
        90 => new PdfRect(bottom, left, height, width),
        180 => new PdfRect(right, bottom, width, height),
        270 => new PdfRect(top, right, height, width),
        _ => new PdfRect(left, top, width, height),
    };
}
```

For a field on two pages, the second of them turned and cropped, it prints:

```text output=WhereAFieldStands
page 1: 100 from the left, 50 from the top, 200 wide, 24 high
page 2: 40 from the left, 70 from the top, 150 wide, 30 high
```

- It is right for a field in several places, and for pages that are turned or cropped.
- Of two fields with one name it finds the first only. A place that no page lists is left out.
- Change these before `SetValue`, which draws the text. To make a place wider, change its `Rect` before that:
  `rect.Items[2]` is one of its sides in the file, the right one where the page is not turned.

## A value the font cannot write

The font of a form often has the letters of Western Europe only, and sometimes not even those for
certain. `SetValue` then draws the whole value in the built-in font that is most like it, the one
[Flatten takes](#what-flatten-refuses), with the size, colour and alignment of the field. Every viewer
shows it.

- The font is embedded in the file, once for each style that is used. It holds the letters of the
  European languages, so that the field can still be typed in: 40 to 50 KB more in the file.
  It leaves the file with the last field that is drawn in it, but can stay after pages were removed
  or imported.
- While the field is drawn so, its own setting for text (`/DA`) names the built-in font. The setting
  it had is kept beside it, and comes back when you set a value its own font can write.
- Where the family of the field's font is not one NuxPdf knows, `SetValue` takes Arimo, or Tinos or
  Cousine where the form describes the font as one with serifs or of fixed width. It does not for a
  font of symbols.
- At a size the field sets itself, the value is drawn smaller where the built-in font needs more room
  than the field has, but not below 4 points. What does not fit at 4 points is cut off at the edge
  of the field, as any viewer does, with [a warning](#a-value-that-has-no-room-in-its-field).
  `Flatten()` does the same.

Some values cannot be drawn: one with a character that neither a built-in font nor
[one you give the form](#names-in-japanese-thai-and-other-scripts) has; one with more
characters than the field has boxes; and the others that
[What Flatten refuses](#what-flatten-refuses) lists. `SetValue` stores such a value, draws nothing, and
the file asks viewers to draw the fields (`/NeedAppearances`). `pdf.Warnings` then has a warning of the
kind `FieldNotDrawn`, with the name of the field and the reason, and never with the value. Look for
it: many viewers then draw every field of the form again, so that fields you did not set can look
different, such as a ticked box that looks empty. A file opened with `PdfOpenOptions.Strict` has the
warning too.

Set the field to a value that can be drawn, and the warning goes. With the last such warning the request
to viewers goes too, unless the file came with it or fields were imported in between. When you open a saved
file again, nothing in it says who made the request. It then goes with the last value that was left, but only if
every other field is seen to show its value: an empty field shows no text, and any other has a drawing just
as NuxPdf makes it. Otherwise it stays.

## Names in Japanese, Thai and other scripts

The built-in fonts have Latin, Greek and Cyrillic letters. For a customer called 田中 or สมชาย, give the form a font file that has
the characters, before you set the values:

```csharp sample=FillInWithAFontOfYourOwn
using NuxPdf;

var pdf = PdfDocument.Open("form.pdf");

// For names in Japanese. A font file is needed: the built-in fonts have none of these characters.
pdf.Form.Font = PdfFontFamily.FromFiles("NotoSansJP-Regular.ttf");

pdf.Form["name"].SetValue("田中太郎");
foreach (var warning in pdf.Warnings) Console.WriteLine(warning.Message);
pdf.Save("filled-in.pdf");
```

`Font` is for `SetValue` and for `Flatten()`, and for every field of the form. It does not matter which fonts the form has.

- For several scripts, give one font after the other: `pdf.Form.Font = japanese.WithFallback(thai, korean);`
- A value is drawn in the first font that has all of its characters: the field's own font, then yours in their order, then the built-in one. Only where none has
  all of them is a value drawn in several fonts, each character in the first that has it. So most values look as they did before.
- A family with a bold face gives it to the fields whose own font is bold.
- Only the characters that are used are put into the file, with the letters of the European languages the font has: some
  25 KB for the first name in a large Japanese font, and 2 KB once the form is flattened. A font with [outlines in CFF](fonts.md) is put in whole.
- Every viewer shows the value as it was drawn, but Firefox, which shows the text of a field that can be filled in in a font of the computer. When somebody
  changes the text, the viewer draws it anew. In Chrome and Firefox, characters outside the
  European languages are then in a font of that computer, or not to be seen where it has none. `Flatten()` avoids both.
- Some font files say that they must not be put into a document that is edited. `SetValue` passes over such a font, and the warning says so. `Flatten()` uses it.
- `pdf.Form.Font` is not saved. Set it each time you open a file to fill it in.
- Accents, the marks of Thai and Lao, and Hebrew with its vowel points stand in a field as they do on a page, from the right where the text runs that way. Lines in Thai can end inside a word there too.
  A Thai or Lao font that does not say where marks go gives a [`ScriptNotSupported` warning](fonts.md#languages). The rows of a list are as far apart as for European text, so
  that the marks of Thai can touch the row above. Arabic, Hindi and the related scripts are not drawn in a field, nor are marks in one with a box for each character.
- **Thai in a field of several lines:** Adobe Reader may show the field empty. It did so where we tried it, on a computer without its font package for Thai. It showed the same
  value in a field of one line, and Hebrew, Japanese, Chinese and Korean in fields of several lines. `SetValue` draws the value, and `pdf.Warnings` has a warning of the kind
  `FieldMayShowEmpty` with the name of the field. If nobody has to type in the form any more, call `Flatten()`: the value is then part of the page, and Adobe Reader showed it.
- A field of a font of symbols, such as a bar code, stays without a drawing, as [What Flatten refuses](#what-flatten-refuses) says. So does one of a simple font whose family NuxPdf does not
  know, where it cannot tell which characters the font has.

A [field you make yourself](make-forms.md) uses the font of its style in the same way, with its fallback fonts.

## A value that has no room in its field

Many forms set the size of the text of a field, such as 10 points. A longer value then does not fit:
`SetValue` stores the whole value and draws it at that size, as a viewer does, and what has no room is
cut off at the edge of the field. `1,234,567.89` can then read as `1,234,56`. `pdf.Warnings` has a
warning of the kind `FieldValueCut` for each such field, with the name of the field and never with the
value. After `Flatten()` the value can no longer be changed, so look for the warning first:

```csharp sample=CheckForCutValues
using NuxPdf;

var pdf = PdfDocument.Open("form.pdf");

pdf.Form["name"].SetValue("Rosa Winter, Friends of the Old Lighthouse, 12 Harbour Road, Springfield");
if (IsCut())
{
    // Try a shorter value. The warning goes when that one shows in full.
    pdf.Form["name"].SetValue("Rosa Winter");
}

if (IsCut())
{
    Console.WriteLine("A value does not show in full, so the form is not flattened.");
    return;
}
pdf.Form.Flatten();
pdf.Save("flattened.pdf");

bool IsCut() => pdf.Warnings.Any(warning => warning.Kind == PdfWarningKind.FieldValueCut);
```

- What is cut off is not seen, but it is in the file: the page holds the whole text, also after `Flatten()`, and a
  program that reads the text of the page finds it. Do not rely on the edge of a field to keep something secret.
- The warning goes from `pdf.Warnings` when the field is set to a value that shows in full.
- It is given for the end of a line, for the lines that are below a field of several lines, and for a
  field that is too low for its text, so that the tops of letters, or the accents on capitals, are
  missing. No value helps in a field that is too low: draw the text on the page instead.
- It is not given for blanks at the end, or for less than half of a stroke at the edge. Nor for a text
  field or a drop-down that leaves the size of its text open: the text is made smaller until all of it
  shows.
- A field that stands in several places has one warning, when one of them or more cut the value. A
  hidden place does not count.
- For a drop-down it goes by the text the chosen option shows. For a list it goes by the chosen option
  too: the list is scrolled until that one shows, and the others may be cut or out of sight.
- A value that is not drawn at all has the warning `FieldNotDrawn` instead, as above. So has one with
  more characters than the field has boxes, beside the one for a value that
  [the form does not allow](#options-of-a-drop-down-and-the-greatest-length). A value that is none of the options of a
  list has that one alone: the list shows that nothing is chosen.
- `Flatten()` gives the warning for a value of another program that it draws itself. It does not look
  at a drawing that is in the file already, so it does not warn when that one is cut. That is also so for a
  file you filled in, saved and opened again: look at the warnings before you save.

## Flatten a form

```csharp sample=FlattenAForm
using NuxPdf;

var pdf = PdfDocument.Open("form.pdf");

pdf.Form["name"].SetValue("Rosa Winter");

// The values become part of the page, and the fields are gone.
pdf.Form.Flatten();

pdf.Save("flattened.pdf");
```

After `Flatten()` the values are part of the page, like any other text. The file looks the same in
every viewer and can no longer be filled in.

- A field with a drawing of its own keeps it. One whose drawing lacks its box (`/BBox`) shows nothing in the viewers we tried,
  whatever its value, and shows nothing here either. `SetValue` draws the field anew.
- The fields leave the file, whatever else in the file refers to them, and so do their values. The value of a
  password field or of a hidden field is not in the saved file, but for the case in the next line. A field in
  a hidden layer is drawn in that layer, so its value is there for whoever shows the layer.
- `pdf.Form.Fields` lists hidden and password fields too, with their values. When you write values elsewhere, such as into the
  `AltText` of a figure or into a log, take the fields you know by name and not all of them: what is in `AltText` is in the
  file for everybody who opens it.
- What is still in the file: a value, an option or a drawing that something else in the file has too, by an entry of the
  PDF format, such as the document's title, or by an entry of the program's own in a part that NuxPdf does not look into
  so closely, such as a font or an attached file. Few programs write such files.
- A text that another part of the file has on its own, such as a script with a name in it or an attached file,
  stays as it is, also when a field had the same text. What else to take out of a file is on
  [Before you pass a file on](existing-pdfs.md#before-you-pass-a-file-on).
- In a tagged file, a screen reader reads the value where the field was. Where nothing can be read, as in a
  password field, it reads the field's tooltip. What was drawn by a field that had no tag, or is in a layer that is or may
  be hidden, is marked as decoration, which a screen reader skips.
- A box that is not ticked has no drawing in many forms. Then nothing is left of it but what the page itself shows, and a
  screen reader does not say that there is a box.
- A value that `pdf.Warnings` says is cut off, with `FieldValueCut`, is not read out: the tooltip is read in its place. For
  a drawing that was in the file when it was opened there is no such warning, also after you filled in the file, saved it
  and opened it again: a screen reader then reads the whole value, with the part that the page does not show.
- A drop-down shows the text of its chosen option. An option can have a value and a text of its own,
  such as `DE` and `Germany`: `SetValue("DE")` chooses it and the page shows `Germany`. A value
  that is none of the options shows as it is.
- A list shows as many of its options as have room, one below the other, with every chosen one on
  light blue. When they do not all have room, it starts at the first chosen one, or where the form
  says the list was scrolled to if every chosen one shows from there. A list that has no options
  shows its values.
- Check boxes and radio buttons show their state.
- A field that has a drawing keeps it, whoever made it. `Flatten()` draws a text field, a drop-down
  or a list from its value only when the field has no drawing. `SetValue` sees to that for the field
  you set: it draws it where it can, and takes the old drawing away where it cannot. The
  fields you did not set keep the drawings they came with, also after the file has been saved and
  opened again and after its pages have been imported into another file.
- A file can say that its drawings are out of date (`/NeedAppearances`), and `SetValue` writes that
  into the file when it leaves a field to the viewer. Many viewers then draw every field again.
  `Flatten()` does not: a field that another program gave a new value without drawing it shows its
  old drawing. Set such a field with `SetValue` to have its value drawn.
- The value is drawn as it is. A format that the maker of the form gave a field, for a date or an
  amount of money, is not applied: after `SetValue("1234.5")` the field shows `1234.5`.
- A field can leave the size of its text to whoever draws it. One line is then as high as the field
  allows, 12 points at most, and smaller when the value would be wider than the field. Several lines
  are 11 points, and half a point smaller at a time until all of them have room. So nothing of the
  value of such a text field is cut off.
- The rows of a list that sets no size are always 12 points and are not made smaller. A long option
  is cut off at the edge of the list.
- At a size the field sets itself, text in the field's own font is not made smaller, nor are the rows
  of a list. Text in a built-in font is, down to 4 points. What has no room then is cut off at the edge
  of the field: the end of a long line, the last of several lines, the end of a long option of a
  list. A [warning](#a-value-that-has-no-room-in-its-field) says so when that is part of the value.
- A field that is turned on its side or upside down (`/MK` with `/R` 90, 180 or 270) is drawn turned
  about its place, counterclockwise: its lines run along the side they run along in a viewer, with
  its size, colour, background and border. Where the page is turned as well, the text reads upright
  when the field is turned by as much.
- A field with one box for each character, such as one for a date or an account number, is drawn with
  each character in the middle of its box. The boxes are as wide as each other, as many as the
  greatest length of the text (`/MaxLen`). A space, and a line end, leave their box empty. The text
  starts in the first box, ends in the last when the field places its text to the right, and when it
  is centred leaves as many boxes empty before it as after it. No lines are drawn between the boxes:
  they are there where the page has them. At a size the field sets itself, a wide character may stand
  over the lines of its box; where the size is left open, the text is small enough for every
  character to have room in its box. A field that asks for boxes and has no greatest length, or has
  several lines or names a file, is drawn as one without them, as the PDF specification says.
- In a field of several lines, a line keeps the spaces it begins with, and they count where the text
  is centred. Spaces at its end, or where it is wrapped, are left out and count nowhere, and a line of
  spaces is an empty line. Where the first word has no room after the spaces, the line starts with the
  word.
- A border is drawn as the form says (`/BS`, or `/Border` where a field has only that): its width, and solid, dashed,
  raised, sunk or as a line below. Where the form does not say it, or gives a width of 0, it is 1 point wide and solid.
  A field without a color for its border has none. The text moves aside for a wide border where the field has room, and
  a border that would still touch the text is drawn thinner. `SetValue` draws it so too.
- A field that `SetValue` emptied shows its background and border and no text. A field without a
  value and without a drawing shows nothing.

### One file with the forms of many people

```csharp sample=FillInForManyInOneFile
using NuxPdf;

byte[] form = File.ReadAllBytes("form.pdf");
var all = new PdfDocument();
foreach (string person in new[] { "Ada", "Grace", "Linus" })
{
    var pdf = PdfDocument.Open(form);
    pdf.Form["name"].SetValue(person);
    // One that has no room in its field, or that the form does not allow, such as one that is too long. Flattened, nobody can tell.
    var bad = pdf.Warnings.FirstOrDefault(warning => warning.Kind is PdfWarningKind.FieldValueCut or PdfWarningKind.FieldValueNotAllowed);
    if (bad is not null)
    {
        Console.WriteLine($"{person}: nothing is saved. {bad.Message}");
        return;
    }
    pdf.Form.Flatten();
    // All pages of the form.
    all.ImportPages(pdf);
}
all.Info.Title = "Membership forms";
all.Save("all-forms.pdf");
```

To fill them in on several threads, see
[Build in parallel, then merge](existing-pdfs.md#build-in-parallel-then-merge).

## What Flatten refuses

`Flatten()` draws a value only when it is certain to come out right. It draws it in the field's own
font when that font is certain to show every character of it at the right place: a simple font
(Type 1 or TrueType) that is not a subset, with its widths in the file or one of Helvetica, Times and
Courier, in Windows-1252. With Mac Roman, the standard encoding, or Helvetica, Times or Courier
without an encoding, that is the letters, digits and signs of ASCII, except the apostrophe and the
grave accent. An encoding can also name the character of a code (`/Differences`), and then that code
shows that character: the Helvetica that Acrobat gives a form names accented letters, the apostrophe,
the euro sign and curved quotes that way, and they are drawn in it.

`SetValue` draws in the same fonts, and in a few cases more, as
[A value the font cannot write](#a-value-the-font-cannot-write) says. `Flatten()` keeps what it drew.

Any other value is drawn in the font you gave the form ([`pdf.Form.Font`](#names-in-japanese-thai-and-other-scripts)), or in a built-in font, where the field's font is of a family of text that
NuxPdf knows: Arimo for Helvetica, Arial, Verdana, Tahoma, Calibri, Segoe UI, Microsoft Sans Serif
and other sans-serif families; Tinos for Times, Times New Roman, Georgia, Cambria, Palatino and other
serifs; Cousine for Courier, Courier New, Consolas, Lucida Console, Menlo and other fonts of fixed
width. Each is bold or italic as the font's name or description says. The family is told by the
font's name alone, without case, spaces, hyphens and underscores, a subset's tag, and the words at its
end of a style, a weight, a width, PostScript or a maker's edition, such as Bold, Italic, Roman, Light,
Narrow, BdCn, PS, MT, LT, Std and Pro: TimesNewRomanPS-BoldMT is Times New Roman in bold,
HelveticaNeue-Roman is Helvetica Neue, and HelveticaLTStd-Bold is Helvetica in bold. A narrow font is
drawn in one of ordinary width. Where the form describes the
font, the description must also say that it is not a symbol font. The names Acrobat gives the
standard fonts, such as `/Helv`, `/TiBI` and `/CoBo`, are Helvetica, Times and Courier. A field whose
font the form does not have is drawn so too, where the name it gives the font is of such a family, as
`/Helv` and `/Arial` are; under another name, such as `/F1`, it is refused. No built-in font stands in
for a font of any other family, whatever its description says: a font of pictures, signs or bars,
such as Wingdings, MT Extra or Code39, shows other things at the codes of letters. So are drawn the
values of a field whose font holds only the characters its file used, is of another kind, or has an
encoding or widths NuxPdf does not know for certain. Greek, Cyrillic and Central European letters are
drawn so, in the size, colour and place the field gives them. The built-in font is embedded once in
the file, however many fields use it, and only once no field is refused: a refused `Flatten()` draws
nothing.
It comes with NuxPdf in the assembly `NuxPdf.Fonts`: where a program is deployed without that
assembly, `Flatten()` throws `InvalidOperationException` before it changes anything, and its message
says to deploy `NuxPdf.Fonts.dll` with the program, next to `NuxPdf.dll`.

When one field cannot be drawn either way, `Flatten()` throws `PdfNotSupportedException` before it
changes anything. The message names such fields, the first ten of them and how many more there are,
and gives the reason for each, with a character as its number, such as `U+05E9`, and never a value.
A name longer than 60 characters is cut. The reasons:

- The field is turned by something other than a quarter turn, a half turn or three quarters of one.
- The field has one box for each character, and its text has more characters than it has boxes. A
  character is one of Unicode, also where .NET writes it as two `char`.
- The number of its boxes (`/MaxLen`) is not a whole number from 1 to 2,147,483,647.
- The text of such a field is centred and cannot have as many empty boxes before it as after it, such
  as three characters in eight boxes: the PDF specification does not say which box it starts in.
- At the size such a field sets for its text, a character would reach into the one beside it, or over
  the edge of the field.
- The text of such a field has a character that shows nothing, such as a soft hyphen or a zero-width
  space.
- The field has no rectangle on the page.
- The field does not name a font and a size for its text, or sets more than a font, a size and a
  colour. A number there is digits with a sign and a decimal point at most, no further than
  2,147,483,647 either way. A colour is one number for grey, three for red, green and blue or four
  for cyan, magenta, yellow and black.
- What the field sets for its text (`/DA`) is longer than 1,000 bytes.
- The value is longer than 1,000,000 characters, or the options that a list shows at once are, or there are
  more than 10,000 of these.
- The value is long and stands in very many places. Each text of more than 100 characters is drawn once
  whatever its length. Drawn again, in other places of the field or in other fields that share it, such texts
  may come to 20 million characters, and 100 for each field of the form, counting each size that is tried.
- The size the field sets for its text is below 0, or above 0 and below a hundredth of a point. This, the
  length of `/DA` and the font, size and colour hold too for what one of the places the field stands in
  sets for itself.
- Drawing the field would take a number beyond 2,147,483,647 either way, or one that is not a number:
  its rectangle, a colour, the size of its text, or where its text goes.
- The font cannot show the value, and is of no family of text that NuxPdf knows, as above: a symbol
  font, such as ZapfDingbats or Wingdings, whose letters are other pictures that no other font shows,
  a font of bars, a family NuxPdf does not know, a font that has no name (`/BaseFont`), a Type 3 font,
  whose characters are drawings in the file, or a font the form does not have under a name such as
  `/F1`; or the form's description of the font does not say that it is not a symbol font. The reason
  is what stands in the way in the field's own font.
- The value has a control character other than a line end in a field of several lines, such as a
  tab, which neither font draws. In a field of one line, a byte order mark (`U+FEFF`) is refused too.
- The value has a character that cannot be read, `U+FFFD`: what the file has there is half of a
  surrogate pair, or bytes that are no character, or that sign itself.
- The value has only characters that show nothing, such as a zero-width space, and the field's own font
  cannot show it. The reason is what stands in the way in that font.
- The value is in a script from right to left whose letters join, such as Arabic, or in one whose letters NuxPdf cannot put together yet, such as Hindi.
- The value has a mark that belongs to the character before it, and the font has no place for it there. Accents, the marks of Thai and Lao and the vowel points of Hebrew
  are drawn where the font has them, but not in a field with one box for each character: there, only marks that the text has in one character with their letter are drawn.
- The value has a mark that turns what follows it to the left (U+202B, U+202E, U+2067). The
  others that come with copied phone numbers and dates (U+200E, U+200F, U+202A, U+202C, U+202D, U+2066, U+2068,
  U+2069) are taken and not drawn, but for a field with one box for each character, which refuses them.
- The value has a character that neither the built-in font nor one you gave the form has, such as Chinese or an emoji: the
  built-in fonts have Latin, Greek, Cyrillic and Vietnamese. [Give the form a font](#names-in-japanese-thai-and-other-scripts) that has it. Characters in
  color, as most emoji are, are not drawn in any.
- In a list, the last five go for every option that is drawn, chosen or not.
- The field leaves the size of its text to whoever draws it, and the value does not fit in the field
  at 4 points.
- A list has several chosen options, and they do not all show in the list at once.
- A check box or a radio button is on, and the form has no drawing for that.

A hidden field is not drawn and a field without a value shows no text, so they are never refused. To
get past a refusal, give the field a value that can be drawn, or save the form without flattening it.

`Flatten()` draws the fields onto their pages, so it looks at what each page that has annotations
names as its content (`/Contents`), which has to be a stream or an array of streams. In a file opened
with `Strict`, a page that names something else there makes `Flatten()` throw `PdfFormatException`
before it changes anything. Without `Strict` such a page is left without that content, with a warning
of the kind `ObjectRepaired`, and the form is flattened: see
[Open a file you do not trust](existing-pdfs.md#open-a-file-you-do-not-trust).

`Flatten()` also throws `PdfNotSupportedException` when pages list the same fields and annotations again and
again, more than a million times: each field would be drawn on each page. No real file comes near these numbers.

## A form with a fault

A form in a file from someone else can break the rules of PDF. NuxPdf adds a warning to
`pdf.Warnings`, of the kind `PdfWarningKind.ObjectRepaired`, for these three faults, at the moment it
reads them. In a file opened with `PdfOpenOptions.Strict` the same message is thrown as
`PdfFormatException`, before anything is changed.

- Two or more fields have one name. Read when `pdf.Form` is first used: with `Strict`, `pdf.Form`
  throws.
- The setting for a field's text (`/DA`) is not written as page content is: no font name and number
  come before the operator that sets the font, or a colour operator (`g`, `rg`, `k` and the same in
  capitals) does not come after exactly the numbers it takes, with nothing left over. `NaN`,
  `Infinity`, `1e1` and a number beyond 2,147,483,647 either way are not numbers there. Another
  operator, such as one for the spacing of characters, is no fault: the field is not drawn by it,
  and nothing is warned of.
- The encoding of a field's font gives a code that is not a whole number.

The last two are read when `SetValue` sets a text field that has them, and when `Flatten()` has to
draw a field by them. Without `Strict`, `SetValue` stores the value of a field with such a `/DA` and
leaves the field to the viewer, and `Flatten()` refuses a form in which such a field has a value and no
drawing, as [What Flatten refuses](#what-flatten-refuses) says. A field with such a font is drawn by
both in a built-in font where the font is of a family of text NuxPdf knows, as above, and treated the
same as one with such a `/DA` where it is not; the warning says which. No value is changed or left out because of a fault.

## A form that is also an XFA form

XFA is an older kind of form, which only some viewers show. A file can have its form twice: as fields,
which NuxPdf reads and fills in, and as an XFA form with the same values. A viewer that knows XFA shows
the form from that one.

- `SetValue` and `SetChecked` change the fields. The XFA form would go on showing the old value, so the
  first call that sets a field takes it out of the file. Every viewer then shows the fields. What only
  the XFA form had is gone, such as its calculations and its checks of what is typed in. `pdf.Warnings`
  has a warning of the kind `XfaFormRemoved`. A call that is refused takes nothing out.
- The same happens when a field goes with a page that you remove, as the XFA form would keep its value in
  the file, and when `ImportPages` brings fields into a file that has an XFA form, which does not know
  them. For removed pages the warning is there after the file is saved. When the last field goes with
  its page, the whole form goes, with the same warning.
- As long as the fields stay as they are, the XFA form does too: a file that you only read, draw on or
  save keeps it.
- The XFA form can have the title, the author and other values of `pdf.Info` too. When you change or clear one
  of them, the XFA form stays as it is, and after the save `pdf.Warnings` has a warning of the kind
  `MetadataNotUpdated` that names what it still has. In a form that has fields, setting one takes the XFA form
  out, and so does `Flatten()`.
- `Flatten()` removes the whole form, the XFA form with it, and gives no warning for that. The page shows
  the values of the fields. `Merge` and `ImportPages` bring the fields along and not the XFA form.
- Some files have their form as XFA only. `pdf.Form.Fields` is empty then,
  and `pdf.Warnings` has a warning of the kind `XfaFormNotRead` once you have used `pdf.Form`. The pages of
  such a file often only say that the viewer cannot show the form. NuxPdf cannot fill it in, and
  `Flatten()` throws `PdfNotSupportedException` and changes nothing: what was filled in would be lost.
  It keeps the XFA form, also when `ImportPages` brings fields into the file. But once that file is
  saved and opened again, NuxPdf cannot tell it from one that has its form twice: setting a field then
  takes the XFA form out, with what was filled in. If you remove pages from such a file, what they
  showed may still be in the XFA form, and NuxPdf cannot take it out: the same warning says so after the
  file is saved, when one of the removed pages was in the file as it was opened. Do not pass it on as a
  file without those pages.
- A file can ask viewers to make its pages from the XFA form (`/NeedsRendering`). `XfaFormNotRead` is
  given for it too, also when it has fields. If you set a field, the request is taken out with the XFA form
  and viewers show the pages that are in the file, so look at them before you use the result.

Neither of the two is damage: a file opened with `PdfOpenOptions.Strict` has the warnings too, and is not
refused.

## A form with usage rights

Some publishers sign a form so that Adobe Reader offers more for it than it does otherwise, such
as saving the filled-in form or adding comments. These usage rights are a signature over the bytes of the file
as the publisher wrote it (`/Perms` in the document catalog, with `/UR3`, or `/UR` in older files).

- NuxPdf writes a file anew when it saves, so the signature cannot fit the saved file, whether anything was
  changed or not. Adobe Reader tells its reader that the document was changed when it finds usage rights
  that do not fit, and switches them off.
- So `Save` takes the usage rights out, and `pdf.Warnings` has one warning of the kind `UsageRightsRemoved`.
  The saved file is an ordinary form: every viewer opens it, shows its fields and lets them be filled in.
  What the rights added in Adobe Reader is no longer offered there. A save that is refused gives no such
  warning.
- Nothing else goes with them. A certification of the document (`/DocMDP`) stays in the file. It is a signature, which a
  save breaks, and a warning of the kind `SignatureBroken` says so.
- A file without usage rights is saved as before, with no warning.
- Pages that are imported or merged into another document never bring usage rights along.

## A form that its publisher has locked

Many forms are published so that anyone can open them and only the publisher, who has the owner password,
can change them. Such a file says what a person may do with it, and most permit filling in the form. NuxPdf
saves a filled-in copy of such a form without the owner password, and nothing else. (A file that permits more, and that
opens without a password, can be changed in those ways as well: see
[A file that opens without a password](password-protection.md#a-file-that-opens-without-a-password).)

```csharp sample=FillInALockedForm
using NuxPdf;

// Anyone can open this form, and only its publisher can change it.
var pdf = PdfDocument.Open("locked-form.pdf");
Console.WriteLine($"Opened with the owner's rights: {pdf.Security.HasOwnerAccess}.");
Console.WriteLine($"The file permits: {pdf.Security.Permissions}.");

pdf.Form["name"].SetValue("Rosa Winter");
pdf.Form["agree"].SetChecked(true);
// Saved with the passwords and the permissions of the publisher.
pdf.Save("filled-locked.pdf");

// Anything but the value of a field is refused when it is saved.
pdf.Info.Title = "My own title";
try
{
    pdf.Save("changed.pdf");
}
catch (PdfPasswordException)
{
    Console.WriteLine("With another title it is not saved.");
}
```

```text output=FillInALockedForm
Opened with the owner's rights: False.
The file permits: Print, FillForms.
With another title it is not saved.
```

- **When it is saved.** The file permits filling in (`Security.Permissions` has `FillForms` or `Annotate`),
  and nothing but the values of fields was changed, with `SetValue` and `SetChecked`.
- **What the copy is.** It has the protection of the file: the same passwords, the same permissions, the same
  kind of encryption. Anyone can open it as before, and the publisher's password still gives the owner's
  rights. Saving writes the time of saving as the modification date, as every save does.
- **What is refused,** when the document is saved, with `PdfPasswordException`: drawing on a page,
  `Flatten()`, adding, removing, moving or importing pages, bookmarks, links, `Info`, the language,
  `Security.Encrypt(...)` and `Security.RemoveEncryption()`, and every change made through `Catalog`,
  `Trailer` or a `Dictionary`, a value written into a field's dictionary by hand included. The message
  says what is allowed and names the first object that differs from the file. A change that is taken
  back, or that `SetValue` overwrites, is no change. `Reproducible` is refused too, as for every
  protected file, with `InvalidOperationException`.
- **What counts as a change though nothing was drawn:** reading `page.Graphics` or `pdf.Structure`, which
  makes them ready to be written to. So do not measure text with `page.Graphics.MeasureString` in such a
  document: `new PdfFont(PdfFontFamily.Arimo.Regular, 12).MeasureWidth("Ada")` needs no page.
- **A field the file marks as read-only** (`IsReadOnly`), or that shares its name with an entry that is,
  cannot be set in such a document: the save is refused and names the field. A viewer would not let a
  person change it either.
- **A signed or certified file** is refused, because a copy with other values is no longer what was signed.
  Usage rights are no such signature, and are taken out: see
  [A form with usage rights](#a-form-with-usage-rights).
- **A file that had to be repaired** to be read is refused: the copy would differ from the file in more
  than the values. `Warnings` says what was repaired. A form with a fault that changes nothing in the file,
  as in [A form with a fault](#a-form-with-a-fault), is saved.
- **An XFA form beside the fields** is taken out when a field is set, as in every file: see
  [A form that is also an XFA form](#a-form-that-is-also-an-xfa-form).
- **It takes longer.** To be certain that nothing else was changed, saving reads the file a second time,
  sets the same fields in it and compares what the two would write. One such save takes nearly twice as
  long as one with the owner password, and needs memory for the file once more while it lasts, about
  twice the size of the file for AES-256. For further saves of the same document see
  [One locked form for many people](#one-locked-form-for-many-people).
- **One thread at a time.** The rule holds for a document that one thread uses at a time, as everything
  of a document does. A program that changes the document from another thread while it is being saved is
  not covered by it.
- With the owner password, `PdfDocument.Open("form.pdf", password: "...")`, everything is allowed as before.

### One locked form for many people

Open the form once, and set and save it for each person:

```csharp sample=FillInALockedFormForMany
using NuxPdf;

var pdf = PdfDocument.Open("locked-form.pdf");
foreach (string person in new[] { "Ada", "Grace", "Linus" })
{
    // One open document for all. A value stays until it is set again, so set every field for each person.
    pdf.Form["name"].SetValue(person);
    pdf.Save($"locked-{person}.pdf");
}
```

Two things keep the values of one person out of the copy of another:

- **Set every field for every person,** also one that this person leaves empty: `SetValue("")` for text,
  `SetChecked(false)` for a check box. A value stays until it is set again.
- **Do not share the document between requests.** A program that fills forms for several people at the same
  time, as a web server does, opens the form for each of them, or puts a lock around setting and saving.

A save takes the same time however many came before it. From its second save on, the document keeps the
second reading of the file in memory, about as much again as the document itself takes, until it is disposed
or no longer used, and each save reads over the bytes the document was opened from once (about half a
millisecond for each megabyte). Do not change a `byte[]` that a document was opened from while the document
is in use, because each save reads it again.

## When something goes wrong

| What you did | What you get | What to do |
| --- | --- | --- |
| `PdfDocument.Open("form.pdf")` when there is no such file | `FileNotFoundException`, or `DirectoryNotFoundException` when its folder is not there either | Check the path. A path without a folder is looked for in the current folder. |
| Opened a file that is not a PDF, or is damaged | `PdfFormatException` | See [Open a file you do not trust](existing-pdfs.md#open-a-file-you-do-not-trust). |
| Opened a PDF that has a password, without the password | `PdfPasswordException` | Pass the password. See [Password protection](password-protection.md). |
| `pdf.Form["name"]` on a PDF that has no form | `KeyNotFoundException`, which says that the PDF has no form fields | Look whether `pdf.Form.Fields.Count` is 0 before you fill it in. |
| `pdf.Form["nmae"]`, a name the form does not have | `KeyNotFoundException`, with the name in the message | Use `pdf.Form.FindField("nmae")`, which gives `null`, or list the names in `pdf.Form.Fields`. |
| `SetValue("purple")` on radio buttons or a check box that have no such option | `ArgumentException`, with the options in the message | Use one of `field.States`, or `"Off"` to clear the field. |
| `SetValue` on a push button, a signature field or a field of a type NuxPdf does not know | `InvalidOperationException` | Such a field has no value to set. `field.Type` says what a field is. |
| `SetValue(null)` | `ArgumentNullException` | Use `""` to empty a text field. |
| `SetChecked` on a field that is not a check box, such as radio buttons | `InvalidOperationException` | Use `SetValue` with the name of an option. |
| `SetValue` on a field whose `IsReadOnly` is `true` | No exception: the value is set | Check `IsReadOnly` yourself if your program should leave such fields alone. |
| `SetValue` on a list or a drop-down with a value that is none of its options, or on a text field with more characters than it takes | No exception: the value is set, and `pdf.Warnings` has a warning of the kind `FieldValueNotAllowed` | Use one of `field.Options`, or a value no longer than `field.MaxLength`. See [Options of a drop-down, and the greatest length](#options-of-a-drop-down-and-the-greatest-length). |
| `SetValue` with a value that cannot be drawn, such as Chinese without a font for it | No exception: the value is set, and `pdf.Warnings` has a warning of the kind `FieldNotDrawn` | Set `pdf.Form.Font` to a font that has its characters, before the value. See [Names in Japanese, Thai and other scripts](#names-in-japanese-thai-and-other-scripts). |
| `SetValue` with Thai text in a field of several lines | No exception: the value is set and drawn, and `pdf.Warnings` has a warning of the kind `FieldMayShowEmpty`, as Adobe Reader may show the field empty | If nobody has to type in the form any more, call `Flatten()`. See [Names in Japanese, Thai and other scripts](#names-in-japanese-thai-and-other-scripts). |
| `SetValue` with a value that has no room in the field, at a size the field sets | No exception: the value is set, and `pdf.Warnings` has a warning of the kind `FieldValueCut` | Before you call `Flatten()`, set a shorter value, or draw the text on the page where the field is too low for it. See [A value that has no room in its field](#a-value-that-has-no-room-in-its-field). |
| `Flatten()` on a form with a field it cannot draw exactly | `PdfNotSupportedException`, with the names of such fields, ten at most, and the reasons in the message. Nothing has been changed | See [What Flatten refuses](#what-flatten-refuses). Change the value, or save the form without flattening it. |
| `Flatten()` on a form with a drawing that would be placed on its page with a number beyond 2,147,483,647 either way | `PdfNotSupportedException`, whose message names the field of the first such drawing, where it has one. Nothing has been changed | The file's drawing of a field is far larger or smaller than the field. Save the form without flattening it. |
| `Flatten()` on a file opened with `Strict`, where a page that has annotations names something other than a stream or an array of streams as its content | `PdfFormatException`, whose message names the page. Nothing has been changed | The file is damaged. Open it without `Strict` to flatten it with that page left without the content that could not be used, and read `Warnings`. |
| Used the form after `Flatten()` | There are no fields any more, so `pdf.Form["name"]` throws `KeyNotFoundException` | Fill in every field before you flatten. |
| `SetValue` or `SetChecked` on a field you kept in a variable from before `Flatten()` | `InvalidOperationException` | The field is no longer part of the file. Fill in every field before you flatten. |
| `pdf.Form["name"]`, `SetValue` or `SetChecked` for a field that was only on pages you removed | `KeyNotFoundException` from `pdf.Form["name"]`, and `InvalidOperationException` for a field you kept in a variable. Both messages say that the pages were removed | The field is no longer part of the file. `pdf.Form.FindField("name")` gives `null` for it. |
| `pdf.Save(...)` for a file opened without its owner password, when the file does not permit filling in, or something else was changed that it does not permit | `PdfPasswordException`, saying which of the two it is, and for the second what was found | Change nothing but the values, or open the file with the owner password. See [A form that its publisher has locked](#a-form-that-its-publisher-has-locked). |
| `SetValue` on a field whose `IsReadOnly` is `true`, in a file opened without its owner password | No exception from `SetValue`; `Save` throws `PdfPasswordException`, naming the field | Leave such fields as they are, or open the file with the owner password. |
| `pdf.Save("out/filled.pdf")` when the folder `out` is not there | `DirectoryNotFoundException` | Make the folder first with `Directory.CreateDirectory("out")`. |

## Not supported

- XFA forms. In a file that has both, NuxPdf goes by the fields: see
  [A form that is also an XFA form](#a-form-that-is-also-an-xfa-form).
- Choosing several options of a list that allows it: `SetValue` chooses one. A list that another
  program gave several values is flattened when they all show in the list at once, and refused when
  they do not.
- Arabic and other scripts from right to left whose letters join, and Hindi and the related scripts. `SetValue` leaves such a value to the viewer, with a warning, and `Flatten()` refuses
  the form: see [What Flatten refuses](#what-flatten-refuses).
