using NuxPdf;

/// <summary>The third program of docs/guide/describe-your-pdf.md: what an assistant writes from the description above it.</summary>
public static class DescribedFormSamples
{
    public static void FormFromAnObject()
    {
        #region Sample: FormFromAnObject
        var registration = new Registration(17, "Ada Lovelace", AcceptsRules: true, Team.South);

        var pdf = PdfDocument.Open("form.pdf");
        var form = pdf.Form ?? throw new InvalidOperationException("form.pdf has no form.");

        // On the left the name of a field in the form, on the right what goes into it.
        var values = new Dictionary<string, string?>
        {
            ["name"] = registration.FullName,
            // A group of radio buttons takes the name of one of its options.
            ["color"] = registration.Team switch { Team.North => "red", Team.South => "blue", _ => null },
        };
        foreach (var (field, value) in values)
        {
            // A name that the form does not have throws KeyNotFoundException, which names it.
            if (value is not null) form[field].SetValue(value);
        }
        form["agree"].SetChecked(registration.AcceptsRules);

        // One that has no room, cannot be drawn, or is none that the form allows.
        var bad = pdf.Warnings.Where(warning => warning.Kind is PdfWarningKind.FieldValueCut or PdfWarningKind.FieldNotDrawn
            or PdfWarningKind.FieldValueNotAllowed).ToList();
        if (bad.Count > 0)
        {
            foreach (var warning in bad) Console.WriteLine(warning.Message);
            return;
        }
        pdf.Save($"registration-{registration.Id}.pdf");
        #endregion
    }

    #region Types: FormFromAnObject
    public enum Team { North, South }

    public record Registration(int Id, string FullName, bool AcceptsRules, Team? Team);
    #endregion
}
