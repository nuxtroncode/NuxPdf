using System.Text;
using NuxPdf.Layout;
using Xunit;

/// <summary>
/// NUXPDF-247. What the blocks and the words of a Markdown text are, by the rules of CommonMark 0.31.2 and, for tables, of GitHub Flavored Markdown. The examples are our own:
/// those of the specification are under a licence that keeps them out of this repository. Where words would be lost by the rules, NuxPdf departs from them: see "HTML" and "Tables".
/// </summary>
public static class MarkdownReaderTests
{
    // Blocks: h2(..) p(..) ul(li(..)) ol3(li(..)) q(..) code(..) html(..) rule table(a;b|c;d). A list with space between its items has a "+". In the words: {b..} {i..}
    // for bold and italic, `..` for code, <address|words> for a link, !<address|words> for a picture, "/" for the end of a line that stays, and html{..}.
    private static string Read(string text)
    {
        var read = new MarkdownReader(text);
        return string.Join(' ', read.Root.Children.Select(Block).Where(block => block != "p()"));

        string Inside(MarkdownNode node) => "(" + string.Join(' ', node.Children.Select(Block)) + ")";
        string Block(MarkdownNode node) => node.Kind switch
        {
            MarkdownKind.Quote => "q" + Inside(node),
            MarkdownKind.List => (node.Number < 0 ? "ul" : "ol" + node.Number) + (node.IsTight() ? "" : "+") + Inside(node),
            MarkdownKind.Item => "li" + Inside(node),
            MarkdownKind.Paragraph => $"p({Words(node.Text)})",
            MarkdownKind.Heading => $"h{node.Number}({Words(node.Text)})",
            MarkdownKind.Code => $"code({node.Text})",
            MarkdownKind.Html => $"html({node.Text})",
            MarkdownKind.Rule => "rule",
            _ => $"table({string.Join('|', node.Rows!.Select(row => string.Join(';', row.Select(Words))))})" + string.Concat(node.Columns!.Select(column => column.ToString()[0])),
        };
        string Words(string words)
        {
            var said = new StringBuilder();
            foreach (var piece in MarkdownText.Read(words, read.Links))
            {
                foreach (int _ in piece.Closes ?? []) said.Append('}');
                said.Append(piece.Part switch
                {
                    MarkdownPart.Code => $"`{piece.Text}`",
                    MarkdownPart.SoftBreak => " ",
                    MarkdownPart.HardBreak => "/",
                    MarkdownPart.Html => $"html{{{piece.Text}}}",
                    MarkdownPart.LinkStart => $"<{piece.Url}|",
                    MarkdownPart.PictureStart => $"!<{piece.Url}|",
                    MarkdownPart.LinkEnd or MarkdownPart.PictureEnd => ">",
                    _ => piece.Text,
                });
                foreach (int strength in Enumerable.Reverse(piece.Opens ?? [])) said.Append(strength switch { MarkdownText.Bold => "{b", MarkdownText.Struck => "{s", _ => "{i" });
            }
            return said.ToString();
        }
    }

    [Theory]
    // Headings.
    [InlineData("# One\n###### Six ##\n####### no", "h1(One) h6(Six) p(####### no)")]
    [InlineData("#no\n\n## a#\n\n#\n\n\\# b", "p(#no) h2(a#) h1() p(# b)")]
    [InlineData("Title\non two lines\n===\nNext\n-", "h1(Title on two lines) h2(Next)")]
    [InlineData("a\n\n---\nb\n***\n_ _ _\n--", "p(a) rule p(b) rule rule p(--)")]
    [InlineData("> a\n---", "q(p(a)) rule")]
    // Paragraphs and the ends of lines.
    [InlineData("a\nb  \nc\\\nd   \n\n   e", "p(a b/c/d) p(e)")]
    [InlineData("a\r\nb\rc\r\n\r\nd", "p(a b c) p(d)")]
    [InlineData("", "")]
    [InlineData(" \n\t\n", "")]
    // Lists.
    [InlineData("- a\n- b\n* c\n+ d", "ul(li(p(a)) li(p(b))) ul(li(p(c))) ul(li(p(d)))")]
    [InlineData("3. a\n4. b\n7) c", "ol3(li(p(a)) li(p(b))) ol7(li(p(c)))")]
    [InlineData("- a\n\n- b", "ul+(li(p(a)) li(p(b)))")]
    [InlineData("- a\n  - b\n    1. c\n- d", "ul(li(p(a) ul(li(p(b) ol1(li(p(c)))))) li(p(d)))")]
    [InlineData("1. a\n\n   b\n\n       c\n2. d", "ol1+(li(p(a) p(b) code(c)) li(p(d)))")]
    [InlineData("- a\nb\n\nc", "ul(li(p(a b))) p(c)")]
    [InlineData("in\n1986. it was\n- x\n1. y", "p(in 1986. it was) ul(li(p(x))) ol1(li(p(y)))")]
    [InlineData("-\n- a\n-\n\n  b", "ul(li() li(p(a)) li()) p(b)")]
    [InlineData("- - 2. a", "ul(li(ul(li(ol2(li(p(a)))))))")]
    [InlineData("1234567890. a\n\n-b", "p(1234567890. a) p(-b)")]
    [InlineData("-\ta\n\n\tb", "ul+(li(p(a) p(b)))")]
    [InlineData("- # h\n- ~~~\n  c\n  ~~~", "ul(li(h1(h)) li(code(c)))")]
    // Quotations.
    [InlineData("> a\nb\n> # c\n\n> d", "q(p(a b) h1(c)) q(p(d))")]
    [InlineData("> > a\n> b\n>\n>c", "q(q(p(a b)) p(c))")]
    [InlineData("> - a\n> - b\n- c", "q(ul(li(p(a)) li(p(b)))) ul(li(p(c)))")]
    // Code.
    [InlineData("    a\n\n      b\n\nc", "code(a\n\n  b) p(c)")]
    [InlineData("a\n    b", "p(a b)")]
    [InlineData("\t*a*\n \t b", "code(*a*\n b)")]
    [InlineData("```c#\n*a*\n\n  b\n``\n````\nc", "code(*a*\n\n  b\n``) p(c)")]
    [InlineData("  ~~~\n  a\n   b\nc", "code(a\n b\nc)")]
    [InlineData("a\n```\nb\n```\nc", "p(a) code(b) p(c)")]
    [InlineData("``` a`b\nc", "p(``` a`b c)")]
    [InlineData("`a` ``b`c`` ` `` ` `d", "p(`a` `b`c` ```` `d)")]
    [InlineData("`*a*` *`b*`", "p(`*a*` *`b*`)")]
    // Bold and italic.
    [InlineData("*a* _b_ **c** __d__ ***e***", "p({ia} {ib} {bc} {bd} {i{be}})")]
    [InlineData("*a **b** c* **d*", "p({ia {bb} c} *{id})")]
    [InlineData("a*b*c a_b_c 2 * 3 * 4 snake_case_name", "p(a{ib}c a_b_c 2 * 3 * 4 snake_case_name)")]
    [InlineData("**a*b**c \\*d* *e", "p({ba*b}c *d* *e)")]
    [InlineData("*a _b* c_ **(d)**e \"*f*\"", "p({ia _b} c_ **(d)**e \"{if}\")")]
    [InlineData("****a**** *(*b*)*", "p({b{ba}} {i({ib})})")]
    // Links and pictures.
    [InlineData("[a](b) [c *d*](<e f> 'g') [h](i(j)k) [](l)", "p(<b|a> <e f|c {id}> <i(j)k|h> <l|>)")]
    [InlineData("[a](b c) [d] (e) [f](<g) \\[h](i)", "p([a](b c) [d] (e) [f](<g) [h](i))")]
    [InlineData("[a][B] [b][] [b] [c] [ B\n]\n\n[b]: <u v> \"w\"\n[B]: x", "p(<u v|a> <u v|b> <u v|b> [c] <u v| B >)")]
    [InlineData("[a]: b\n[c]:\nd\n'e'\nf [a] [c]", "p(f <b|a> <d|c>)")]
    [InlineData("a\n[b]: c\n\n[b]\n\n[d]: e f", "p(a [b]: c) p([b]) p([d]: e f)")]
    [InlineData("[a [b](c) d](e) ![f [g](h)](i)", "p([a <c|b> d](e) !<i|f <h|g>>)")]
    [InlineData("![a](b) [![c](d)](e) !\\[f](g) ![h]", "p(!<b|a> <e|!<d|c>> ![f](g) ![h])")]
    [InlineData("*[a*](b) [`c](d)`", "p(*<b|a*> [`c](d)`)")]
    [InlineData("<https://a.example/?b=c&d> <e@f.example> <g h:i> <x:y z>", "p(<https://a.example/?b=c&d|https://a.example/?b=c&d> <mailto:e@f.example|e@f.example> <g h:i> <x:y z>)")]
    [InlineData("[ẞ]\n\n[SS]: a", "p(<a|ẞ>)")]
    // HTML.
    [InlineData("<div>\n*a*\n\n*b*\n</div>", "p(html{<div>} {ia}) p({ib}) p(html{</div>})")]
    [InlineData("a <b>c</b> <a e='f' g=h/> <I j> <1> <k", "p(a html{<b>}chtml{</b>} html{<a e='f' g=h/>} html{<I j>} <1> <k)")]
    [InlineData("Dear <name>, a List<T>, Task<int>, </name> <b-c> <bc> <p-q> <b", "p(Dear <name>, a List<T>, Task<int>, </name> <b-c> <bc> <p-q> <b)")]
    [InlineData("<name>\n# a\n</name> b", "p(<name>) h1(a) p(</name> b)")]
    [InlineData("- a\n</div>\nb\n<td>c</td>\n<td>d", "ul(li(p(a))) p(html{</div>} b) p(html{<td>}chtml{</td>}) p(html{<td>}d)")]
    [InlineData("a|b\n-|-\n<p>c", "table(a;b)LL p(html{<p>}c)")]
    [InlineData("<!-- a\n\nb --> c\nd", "html(<!-- a\n\nb -->) p(c d)")]
    [InlineData("a\n<!--> b <!---> c <!-- d\n- e --> f <!-- g", "p(a html{<!-->} b html{<!--->} c <!-- d) ul(li(p(e --> f <!-- g)))")]
    [InlineData("<!-- a\n\n# b", "p(<!-- a) h1(b)")]
    [InlineData("> <!-- a\n>\n>   b\n> c\n\n-->", "q(p(<!-- a) p(b c)) p(-->)")]
    [InlineData("a <!-- b --> <?c?> <!D e> <![CDATA[f>]]> <!-- g", "p(a html{<!-- b -->} <?c?> <!D e> <![CDATA[f>]]> <!-- g)")]
    [InlineData("<script>\n\na\n</SCRIPT>b\n\n<style x>c</style>\n<Style\n>\n- d\n</style>", "html(<script>\n\na\n</SCRIPT>) p(b) p(html{<style x>c</style>}) html(<Style\n>\n- d\n</style>)")]
    [InlineData("a <script>b</script> c <script>d\n\n<script>\ne", "p(a html{<script>b</script>} c html{<script>}d) p(html{<script>} e)")]
    [InlineData("<scripts>\na\n</script>", "p(<scripts> a html{</script>})")]
    // Characters.
    [InlineData("&amp; &copy; &#65;&#x42; &#0; &no; &amp &#xD800; &#99999999;", "p(& © AB \uFFFD &no; &amp \uFFFD &#99999999;)")]
    [InlineData("\\a \\\\ \\< \\&amp; a\\", "p(\\a \\ < &amp; a\\)")]
    [InlineData("&#42;a* &#91;b](c)\0", "p(*a* [b](c)\uFFFD)")]
    // Tables.
    [InlineData("| a | b |\n|---|--:|\n| *c* | d\\|e |\nf", "table(a;b|{ic};d|e|f)LR")]
    [InlineData("a | b | c\n:- | :-: | -:\n1 | 2\n1 | 2 | 3 | 4\n\nd", "table(a;b;c|1;2|1;2;3 | 4)LCR p(d)")]
    [InlineData("text\na|b\n-|-\n> c", "p(text) table(a;b)LL q(p(c))")]
    [InlineData("a|b\n-|-|-\n\na\n-\n\n|a|\n|::|", "p(a|b -|-|-) h2(a) p(|a| |::|)")]
    [InlineData("|a|\n|-|\n|`b\\|c`|\n||", "table(a|`b|c`|)L")]
    [InlineData("a|b\n-|-\n1|`x|y`|z|\n1|2|||\n1||3", "table(a;b|1;`x | y` | z|1;2|1;| 3)LL")]
    // Struck out.
    [InlineData("~~a~~ b~~c~~d ~e~ ~~~f~~~ ~~ g~~ ~~h *i~~ j*", "p({sa} b{sc}d ~e~ ~~~f~~~ ~~ g~~ {sh *i} j*)")]
    // What neither of the two specifications has at its core stays as it is.
    [InlineData("- [ ] b $c$ https://d.example www.e.example [^1]", "ul(li(p([ ] b $c$ https://d.example www.e.example [^1])))")]
    public static void ATextIsReadByTheRules(string text, string blocks)
    {
        Assert.Equal(blocks, Read(text));
        // Whether the last line has an end says nothing.
        if (!text.EndsWith('\\') && !text.EndsWith("<b)") && !text.Contains("```c")) Assert.Equal(blocks, Read(text + "\n"));
    }

    [Fact]
    public static void WhatIsDeeperThanTwentyIsText()
    {
        var read = new MarkdownReader(string.Concat(Enumerable.Repeat("> ", 25)) + "a");
        Assert.True(read.TooDeep);
        var node = read.Root;
        for (int i = 0; i < MarkdownReader.MostDepth; i++) node = Assert.Single(node.Children);
        Assert.Equal((MarkdownKind.Quote, "> > > > > a"), (node.Kind, Assert.Single(node.Children).Text));
        Assert.False(new MarkdownReader(string.Concat(Enumerable.Repeat("- ", MarkdownReader.MostDepth)) + "a").TooDeep);
    }

    [Fact]
    public static void WhatHasNoEndIsReadToItsLimit()
    {
        // The longest label has 999 characters, and a title in brackets has no bracket that opens in it.
        string label = new('a', 999);
        Assert.Equal($"p(<b|{label}>)", Read($"[{label}]\n\n[{label}]: b"));
        Assert.Equal($"p([{label}a]) p([{label}a]: b)", Read($"[{label}a]\n\n[{label}a]: b"));
        Assert.Equal("p(<b|a> [a](b (c(d)))", Read("[a](b (c)) [a](b (c(d))"));
        Assert.Equal("p([a](b (c (d) e)))", Read("[a](b (c (d) e))"));
    }

    [Fact]
    public static void ATableHasFortyColumnsAtMost()
    {
        static MarkdownKind KindOf(int columns) => new MarkdownReader(string.Concat(Enumerable.Repeat("|a", columns)) + "|\n" + string.Concat(Enumerable.Repeat("|-", columns)) + "|\n").Root.Children[0].Kind;
        Assert.Equal((MarkdownKind.Table, MarkdownKind.Paragraph), (KindOf(MarkdownReader.MostColumns), KindOf(MarkdownReader.MostColumns + 1)));
    }
}
