using System.Diagnostics;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>NUXPDF-247. A Markdown text can come from anybody, so none may take long: the time grows with the length and no faster.</summary>
public static class MarkdownCostTests
{
    private const int Many = 100_000;
    private static string Repeat(string part, int times = Many) => string.Concat(Enumerable.Repeat(part, times));

    /// <summary>Texts that a reader that looks back, or looks for an end again and again, takes minutes for.</summary>
    public static TheoryData<string, string> Texts => new()
    {
        { "brackets that open", Repeat("[") },
        { "brackets in brackets", Repeat("[") + "a" + Repeat("]") },
        { "pictures that open, then links", Repeat("![") + Repeat("[a](b)") },
        { "links that do not end", Repeat("[a](") },
        { "titles that do not end", Repeat("[a](b \"c") },
        { "addresses that do not end", Repeat("[a](<b") },
        { "references", "[a]: https://a.example/" + new string('b', 1900) + "\n\n" + Repeat("[a] ") },
        { "definitions", string.Concat(Enumerable.Range(0, Many).Select(i => $"[a{i}]: b\n")) },
        { "definitions with a line beneath", Repeat("[a]: b\n=\n") },
        { "stars that open", Repeat("*a ") },
        { "stars that close", Repeat("a* ") },
        { "stars in one run", new string('*', Many) + "a" + new string('*', Many) },
        { "stars and lines", Repeat("*a_b**c__") },
        { "bold in italic", Repeat("**a *b ") + Repeat("c* d**") },
        { "runs of backticks", string.Concat(Enumerable.Range(1, 600).Select(i => "a" + new string('`', i))) },
        { "comments that do not end", Repeat("a <!-- ", 3 * Many) },
        { "scripts that do not end", Repeat("a <script> ") },
        { "comments in quotations", Repeat("> <!-- a\n\n", Many / 4) + "-->" },
        { "comments that end on a later line", Repeat("<!--\n-->a\n") },
        { "tags of blocks", Repeat("a<p>") },
        { "tags of blocks on lines", Repeat("<p>\n") },
        { "text struck out", Repeat("~~a ") + Repeat("b~~ ") },
        { "points with a checkbox", Repeat("- [ ] a\n", Many / 4) },
        { "definitions that are text", Repeat("[a]: b\n\n", Many / 4) },
        { "tags that do not end", Repeat("a <b c=\"") },
        { "tags in quotes", "a" + Repeat("<b c=' d=\" e='") },
        { "quotations in one another", Repeat("> ") + "a" },
        { "lists in one another", Repeat("- ") + "a" },
        { "deep lists, line by line", Repeat(Repeat("- ", 25) + "a\n", Many / 20) },
        { "heads of tables that fit no row", Repeat("|-|-|\n|-|\n") },
        { "tables", Repeat("a|b\n-|-\n\n", Many / 4) },
        { "rows cut short", Repeat("a|", 40) + "\n" + Repeat("-|", 40) + "\n" + Repeat("b\n") },
        { "a row without end", "a|b\n-|-\n" + Repeat("c|") },
        { "blank lines in code", "    a\n" + Repeat("     \n") },
        { "blank lines in an item", "- a\n" + Repeat("\n") + "  b" },
        { "lines of one paragraph", "> a\n" + Repeat("b\n") },
        { "spaces", "a" + new string(' ', Many) + "b" + new string(' ', Many) + "\n" },
    };

    [Theory, MemberData(nameof(Texts))]
    public static void NoTextTakesLongToRead(string kind, string text)
    {
        var section = new Document().AddSection();
        var clock = Stopwatch.StartNew();
        section.AddMarkdown(text);
        InTime(clock.ElapsedMilliseconds < 10_000, $"{kind}: {text.Length} characters took {clock.ElapsedMilliseconds} ms");
    }

    [Theory, MemberData(nameof(Texts))]
    public static void NoTextTakesLongToLayOut(string kind, string text)
    {
        // A tenth of it: a short text can be many pages. The same as a header is laid out for each page, so it is in the text alone.
        text = text[..Math.Min(text.Length, Math.Max(text.Length / 10, 20_000))];
        var doc = new Document();
        doc.AddSection().AddMarkdown(text);
        var clock = Stopwatch.StartNew();
        int pages = doc.Render().Pages.Count;
        InTime(clock.ElapsedMilliseconds < 10_000, $"{kind}: {text.Length} characters on {pages} pages took {clock.ElapsedMilliseconds} ms to lay out");
    }
}
