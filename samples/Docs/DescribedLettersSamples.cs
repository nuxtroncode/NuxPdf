using System.Globalization;
using System.Text.Json;
using NuxPdf;
using NuxPdf.Layout;

/// <summary>The second program of docs/guide/describe-your-pdf.md: what an assistant writes from the description above it.</summary>
public static class DescribedLettersSamples
{
    public static void LettersFromJson()
    {
        #region Sample: LettersFromJson
        // Names such as "joined" in the file go to Joined. A name that is missing, or null where the
        // record does not allow it, throws a JsonException instead of leaving a gap in the letter.
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
        };
        var members = JsonSerializer.Deserialize<List<Member>>(File.ReadAllText("members.json"), options) ?? [];
        if (members.Count == 0)
        {
            Console.WriteLine("There are no members, so there is no letter.");
            return;
        }

        var american = CultureInfo.GetCultureInfo("en-US");
        var doc = new Document { Title = "Letters to members", Language = "en-US" };
        foreach (var member in members)
        {
            // Each section starts on a new page.
            var letter = doc.AddSection();
            string?[] address = [member.Name, member.Street, member.City];
            var to = letter.AddParagraph(string.Join("\n", address.Where(line => !string.IsNullOrWhiteSpace(line))));
            to.SpaceAfter = 36;

            letter.AddParagraph($"Dear {member.Name},");
            letter.AddParagraph($"You have been a member since {member.Joined.ToString("MMMM yyyy", american)}. Thank you.");
            letter.AddParagraph(member.Due > 0
                ? $"Please pay {member.Due.ToString("C2", american)} by March 31, 2027."
                : "Your membership is paid for this year.");
            letter.AddParagraph("Example Valley Residents' Association").SpaceBefore = 24;
        }

        doc.Save("member-letters.pdf");
        foreach (var warning in doc.Warnings) Console.WriteLine(warning.Message);
        #endregion
    }

    #region Types: LettersFromJson
    // A value with a default may be missing in the file.
    public record Member(string Name, string Street, DateOnly Joined, string? City = null, decimal Due = 0);
    #endregion
}
