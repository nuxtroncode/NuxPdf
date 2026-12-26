using System.Text.RegularExpressions;
using NuxPdf;
using Xunit;
using static TestSupport;

/// <summary>
/// Reference document 3, the signature page of samples/Reference/SignaturePage.cs. A signing service puts each
/// signature where it finds that signer's anchor string in the text of the page, so the anchors have to be
/// there once each, in order, where the rules are, and a person must not see them.
/// </summary>
public static class ReferenceSignaturePageTests
{
    private const int Signers = 24, Columns = 2;
    /// <summary>The margins of the page: three quarters of an inch on every side.</summary>
    private const double Margin = 54;
    /// <summary>The least height of a row, which is the room a signer has.</summary>
    private const double RowHeight = 50;
    /// <summary>The tab stop of the date, from the left end of the rule.</summary>
    private const double DateTab = 150;

    private static readonly PdfRect InsideTheMargins = new(Margin, Margin, ReferenceDocuments.LetterWidth - 2 * Margin, ReferenceDocuments.LetterHeight - 2 * Margin);

    private static readonly Regex Anchor = new(@"/(sig|date)(\d+)/");

    private static ReferenceDocuments.Built Document => ReferenceDocuments.Get(ReferenceDocuments.Signatures);
    private static PageContent Page => Document.Pages[0];

    /// <summary>The rules to sign on, one for each signer, in the order of the signers: row by row, left before right.</summary>
    private static List<PageContent.Line> Rules()
    {
        var rules = Page.Lines.Where(line => line.IsHorizontal).OrderBy(line => Math.Round(line.Y1, 2)).ThenBy(line => line.X1).ToList();
        Equal(Signers, rules.Count, "Rules on the page:");
        Equal(Signers, Page.Lines.Count, "Lines of any kind on the page:");
        return rules;
    }

    private static bool Inside(PdfRect inner, PdfRect outer) =>
        inner.X >= outer.X - 0.01 && inner.Right <= outer.Right + 0.01 && inner.Y >= outer.Y - 0.01 && inner.Bottom <= outer.Bottom + 0.01;

    [Fact]
    public static void AllTwentyFourSignersAreOnOnePageOfLetterPaper()
    {
        Equal(1, Document.Pages.Count, "Pages:");
        Equal((ReferenceDocuments.LetterWidth, ReferenceDocuments.LetterHeight), (Page.Width, Page.Height));
        Equal(0, Document.Warnings.Count, "Warnings:");

        var signers = SignaturePage.Signers();
        Equal(Signers, signers.Count);
        Equal(Signers, signers.Select(signer => signer.Name).Distinct().Count(), "Different names:");
        foreach (var (name, _) in signers)
            Assert.Single(Page.Texts, text => text.Shown == name);
        // Nothing on the page is outside the margins.
        Assert.All(Page.Texts, text => Assert.True(Inside(text.Box, InsideTheMargins), $"\"{text.Value}\" is outside the margins: {text.Box}."));
    }

    [Fact]
    public static void EverySignerHasARuleToSignOnInsideTheMargins()
    {
        var rules = Rules();

        Assert.All(rules, rule =>
        {
            Equal((0.75, PdfColor.Black, false), (rule.Width, rule.Color, rule.Dashed));
            Assert.True(rule.X1 >= Margin && rule.X2 <= ReferenceDocuments.LetterWidth - Margin && rule.Y1 >= Margin && rule.Y1 <= ReferenceDocuments.LetterHeight - Margin,
                $"The rule from {rule.X1:0.###} to {rule.X2:0.###} at {rule.Y1:0.###} is outside the margins.");
            // Long enough to sign on and to write a date after the tab stop.
            Assert.True(rule.Length >= DateTab + 72, $"A rule is only {rule.Length:0.###} points long.");
            // Decoration: a screen reader does not announce it.
            Assert.NotNull(rule.Artifact);
        });

        // Two columns of twelve: every rule of a column starts at the same place, and the rows are 50 points apart,
        // the least height the builder gives a row, because the three lines of a signer need less.
        for (int column = 0; column < Columns; column++)
        {
            var inColumn = rules.Where((_, index) => index % Columns == column).ToList();
            Assert.All(inColumn, rule => Near(inColumn[0].X1, rule.X1));
            Assert.All(inColumn, rule => Near(inColumn[0].X2, rule.X2));
            for (int row = 1; row < inColumn.Count; row++) Near(RowHeight, inColumn[row].Y1 - inColumn[row - 1].Y1, $"From row {row} to row {row + 1}:");
        }
        // The two rules of a row are level, and the right one starts after the left one ends.
        for (int row = 0; row < Signers / Columns; row++)
        {
            Near(rules[row * Columns].Y1, rules[row * Columns + 1].Y1);
            Assert.True(rules[row * Columns + 1].X1 > rules[row * Columns].X2, "The rules of the two columns overlap.");
        }
    }

    [Fact]
    public static void EveryAnchorIsOnItsRuleInWhiteSevenPointText()
    {
        var rules = Rules();
        var anchors = Page.Texts.Where(text => Anchor.IsMatch(text.Value)).ToList();
        Equal(2 * Signers, anchors.Count, "Anchors on the page:");

        for (int signer = 1; signer <= Signers; signer++)
        {
            var rule = rules[signer - 1];
            foreach (var (name, offset) in new[] { ($"/sig{signer}/", 0.0), ($"/date{signer}/", DateTab) })
            {
                var anchor = Assert.Single(Page.Texts, text => text.Shown == name);
                // Invisible: white on the white paper, and small.
                Equal((7.0, PdfColor.White), (anchor.Size, anchor.Color), name);
                // The signature anchor at the left end of the rule, the date anchor at the tab stop.
                Near(rule.X1 + offset, anchor.X, $"{name} starts at");
                // It stands on the rule: its baseline is above the rule and less than a line away from it.
                Assert.True(anchor.Y < rule.Y1 && rule.Y1 - anchor.Y < 7, $"{name} has its baseline at {anchor.Y:0.###} and its rule is at {rule.Y1:0.###}.");
                Assert.True(anchor.ShownRight <= rule.X2, $"{name} ends after its rule does.");
                Assert.True(Inside(anchor.Box, InsideTheMargins), $"{name} is outside the margins: {anchor.Box}.");
            }
        }

        // Nothing else is white, and nothing that a person should read is.
        Assert.All(Page.Texts.Except(anchors), text => Assert.NotEqual(PdfColor.White, text.Color));
    }

    [Fact]
    public static void TheNameTheWordDateAndTheRoleAreBeneathTheRuleOfTheirSigner()
    {
        var rules = Rules();
        var signers = SignaturePage.Signers();
        var dates = Page.Texts.Where(text => text.Shown == "Date").ToList();
        Equal(Signers, dates.Count, "\"Date\" on the page:");

        for (int signer = 1; signer <= Signers; signer++)
        {
            var rule = rules[signer - 1];
            var (name, role) = signers[signer - 1];
            var nameText = Assert.Single(Page.Texts, text => text.Shown == name);

            Equal("Arimo-Bold", nameText.Font);
            Near(rule.X1, nameText.X, $"{name} starts at");
            Assert.True(nameText.Y > rule.Y1 && nameText.Y - rule.Y1 < 14, $"{name} is not on the line beneath its rule.");
            // "Date" is on the line of the name, at the tab stop, which is where the date anchor is too.
            var date = Assert.Single(dates, text => Math.Abs(text.Y - nameText.Y) < 0.01 && Math.Abs(text.X - (rule.X1 + DateTab)) < 0.01);
            Near(Page.Texts.Single(text => text.Shown == $"/date{signer}/").X, date.X);
            // The role is the line after, and still in the row of this signer.
            var roleText = Assert.Single(Page.Texts, text => text.Shown == role && Math.Abs(text.X - rule.X1) < 0.01 && text.Y > nameText.Y && text.Y - nameText.Y < 12);
            Assert.True(roleText.Box.Bottom < rule.Y1 + RowHeight - 8, $"The role of {name} runs into the room of the next signer.");
        }
    }

    [Fact]
    public static void AnotherReaderFindsEveryAnchorOnceAndInOrder()
    {
        string text = IndependentReader.TextOf(Document.Pdf);

        var expected = new List<string>();
        for (int signer = 1; signer <= Signers; signer++) { expected.Add($"/sig{signer}/"); expected.Add($"/date{signer}/"); }
        // Every match in the text, in the order of the text: none missing, none twice, none out of order.
        Assert.Equal(expected, Anchor.Matches(text).Select(match => match.Value).ToList());

        // Each anchor is a word of its own, so a service that looks for whole words finds it.
        Assert.All(expected, anchor => Assert.Matches($@"(^|\s){Regex.Escape(anchor)}(\s|$)", text));
        // And the names are there for a person who searches the page.
        Assert.All(SignaturePage.Signers(), signer => Assert.Contains(signer.Name, text));
    }
}
