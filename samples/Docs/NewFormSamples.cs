using NuxPdf;
using NuxPdf.Layout;

public static class NewFormSamples
{
    public static void AFormToFillIn()
    {
        #region Sample: AFormToFillIn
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
        #endregion
    }

    public static void FieldsInATable()
    {
        #region Sample: FieldsInATable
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
        #endregion
    }

    public static void AFieldOnAPageOfAFile()
    {
        #region Sample: AFieldOnAPageOfAFile
        var pdf = PdfDocument.Open("contract.pdf");
        var page = pdf.Pages[^1];

        // In points from the top left corner of the page: 72 from the left, 600 down, 200 wide, 20 high.
        page.AddField(new PdfRect(72, 600, 200, 20), new TextField("customer.number") { MaxLength = 12, Label = "Customer number" });
        page.AddField(new PdfRect(72, 630, 14, 14), new CheckBox("customer.agrees") { Label = "The customer agrees" });

        // The fields are in the form at once, and can be set as those of any other file.
        pdf.Form["customer.number"].SetValue("2027-0113");
        pdf.Save("contract-to-fill-in.pdf");
        #endregion
    }
}
