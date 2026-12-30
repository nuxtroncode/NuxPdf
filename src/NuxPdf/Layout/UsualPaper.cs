namespace NuxPdf.Layout;

/// <summary>The language of a document, for the page settings that go by it: they can be asked for their size at any time, also before the language is set.</summary>
internal sealed class SpokenLanguage
{
    public string? Tag { get => _tag; set => (_tag, RightToLeft) = (value, LayoutEngine.IsRightToLeft(value)); }
    private string? _tag = "en-US";

    /// <summary>Whether it is written from right to left.</summary>
    public bool RightToLeft { get; private set; }
}

/// <summary>The paper that is usual where a language is spoken: for a document whose program sets no size (NUXPDF-292).</summary>
internal static class UsualPaper
{
    /// <summary>
    /// The countries with US Letter: "paperSize" in the Unicode Common Locale Data Repository, release 48 (THIRD-PARTY-NOTICES.md), which has A4 for
    /// all others. The second line is not from there: the other territories of the United States, and Latin America as a whole (419), where most
    /// speakers of Spanish live in countries with Letter.
    /// </summary>
    private static readonly string[] Letter =
    [
        "BZ", "CA", "CL", "CO", "CR", "GT", "MX", "NI", "PA", "PH", "PR", "SV", "US", "VE",
        "AS", "GU", "MP", "UM", "VI", "419",
    ];

    /// <summary>The languages that are taken for one of those countries where none is named. All others have A4: "es" is taken for Spain, as charts do.</summary>
    private static readonly string[] SpokenThere = ["en", "eng", "fil", "tl", "ceb", "chr", "haw"];

    /// <summary>The size for a language tag (BCP 47). Letter where it names neither a language nor a country: nothing is known then, and that is what it always was.</summary>
    public static PageSize For(string? language)
    {
        // Also as a computer names it: "en_GB.UTF-8", "de_DE@euro".
        var parts = (language ?? "").Split('.', '@')[0].Trim().Split('-', '_');
        if (parts[0].Length is not (2 or 3) || !parts[0].All(char.IsAsciiLetter)) return PageSize.Letter;
        // After the language come its extension and the script, of 3 and 4 letters, then the country. What follows a single letter is of another kind.
        string? country = parts.Skip(1).TakeWhile(part => part.Length > 1)
            .FirstOrDefault(part => part.Length == 2 && part.All(char.IsAsciiLetter) || part.Length == 3 && part.All(char.IsAsciiDigit));
        return (country is null ? Is(parts[0], "und") || SpokenThere.Any(one => Is(one, parts[0])) : Letter.Any(one => Is(one, country))) ? PageSize.Letter : PageSize.A4;

        static bool Is(string one, string other) => one.Equals(other, StringComparison.OrdinalIgnoreCase);
    }
}
