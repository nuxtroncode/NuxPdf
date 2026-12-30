using NuxPdf;

public static class FormSamples
{
    public static void ListTheFields()
    {
        #region Sample: ListTheFields
        var pdf = PdfDocument.Open("form.pdf");
        if (pdf.Form is null)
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
        #endregion
    }

    public static void FillInAForm()
    {
        #region Sample: FillInAForm
        var pdf = PdfDocument.Open("form.pdf");
        var form = pdf.Form;
        if (form is null)
        {
            Console.WriteLine("This PDF has no form.");
            return;
        }

        // A text field.
        form["name"].SetValue("Rosa Winter");
        // A check box.
        form["agree"].SetChecked(true);
        // A group of radio buttons: the name of one of its options.
        form["color"].SetValue("blue");

        pdf.Save("filled.pdf");
        #endregion
    }

    public static void OptionsAndGreatestLength()
    {
        #region Sample: OptionsAndGreatestLength
        var pdf = PdfDocument.Open("order-form.pdf");
        if (pdf.Form is not { } form) return;

        foreach (var field in form.Fields)
        {
            if (field.Options.Count > 0) Console.WriteLine($"{field.Name} takes one of: {string.Join(", ", field.Options)}");
            if (field.MaxLength is { } most) Console.WriteLine($"{field.Name} takes {most} characters at most");
        }

        // The page shows "Germany", which is the text of this option.
        form["country"].SetValue("DE");
        form["address.postcode"].SetValue("10115");

        // A value that the form does not allow would be among these, and so is what was repaired in a damaged file.
        foreach (var warning in pdf.Warnings) Console.WriteLine(warning.Message);
        pdf.Save("order.pdf");
        #endregion
    }

    public static void FillInALockedForm()
    {
        #region Sample: FillInALockedForm
        // Anyone can open this form, and only its publisher can change it.
        var pdf = PdfDocument.Open("locked-form.pdf");
        Console.WriteLine($"Opened with the owner's rights: {pdf.Security.HasOwnerAccess}.");
        Console.WriteLine($"The file permits: {pdf.Security.Permissions}.");

        pdf.Form!["name"].SetValue("Rosa Winter");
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
        #endregion
    }

    public static void FillInALockedFormForMany()
    {
        #region Sample: FillInALockedFormForMany
        var pdf = PdfDocument.Open("locked-form.pdf");
        foreach (string person in new[] { "Ada", "Grace", "Linus" })
        {
            // One open document for all. A value stays until it is set again, so set every field for each person.
            pdf.Form!["name"].SetValue(person);
            pdf.Save($"locked-{person}.pdf");
        }
        #endregion
    }

    public static void FillInForManyInOneFile()
    {
        #region Sample: FillInForManyInOneFile
        byte[] form = File.ReadAllBytes("form.pdf");
        var all = new PdfDocument();
        foreach (string person in new[] { "Ada", "Grace", "Linus" })
        {
            var pdf = PdfDocument.Open(form);
            pdf.Form!["name"].SetValue(person);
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
        #endregion
    }

    public static void FlattenAForm()
    {
        #region Sample: FlattenAForm
        var pdf = PdfDocument.Open("form.pdf");
        var form = pdf.Form;
        if (form is null)
        {
            Console.WriteLine("This PDF has no form.");
            return;
        }

        form["name"].SetValue("Rosa Winter");

        // The values become part of the page, and the fields are gone.
        form.Flatten();

        pdf.Save("flattened.pdf");
        #endregion
    }
    public static void CheckForCutValues()
    {
        #region Sample: CheckForCutValues
        var pdf = PdfDocument.Open("form.pdf");
        var form = pdf.Form;
        if (form is null)
        {
            Console.WriteLine("This PDF has no form.");
            return;
        }

        form["name"].SetValue("Rosa Winter, Friends of the Old Lighthouse, 12 Harbour Road, Springfield");
        if (IsCut())
        {
            // Try a shorter value. The warning goes when that one shows in full.
            form["name"].SetValue("Rosa Winter");
        }

        if (IsCut())
        {
            Console.WriteLine("A value does not show in full, so the form is not flattened.");
            return;
        }
        form.Flatten();
        pdf.Save("flattened.pdf");

        bool IsCut() => pdf.Warnings.Any(warning => warning.Kind == PdfWarningKind.FieldValueCut);
        #endregion
    }
    public static void FillInWithAFontOfYourOwn()
    {
        #region Sample: FillInWithAFontOfYourOwn
        var pdf = PdfDocument.Open("form.pdf");
        var form = pdf.Form!;

        // For names in Japanese. A font file is needed: the built-in fonts have none of these characters.
        form.Font = PdfFontFamily.FromFiles("NotoSansJP-Regular.ttf");

        form["name"].SetValue("田中太郎");
        foreach (var warning in pdf.Warnings) Console.WriteLine(warning.Message);
        pdf.Save("filled-in.pdf");
        #endregion
    }
}
