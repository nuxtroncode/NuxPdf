using System.Diagnostics;
using System.Text;
using NuxPdf;
using NuxPdf.Imaging.Vector;
using Xunit;
using static SvgTests;
using static TestSupport;

/// <summary>SVG files made to do harm, or damaged: each is refused when it is loaded, with a message that says why, or is drawn, and none takes long.</summary>
public static class HostileSvgTests
{
    private static string Refused(byte[] file)
    {
        var watch = Stopwatch.StartNew();
        string message = Assert.Throws<PdfNotSupportedException>(() => PdfImage.FromBytes(file)).Message;
        InTime(watch.Elapsed.TotalSeconds < 10, $"it took {watch.Elapsed.TotalSeconds:0.0} s to refuse it: {message}");
        return message;
    }

    private static string Many(string text, int times) => new StringBuilder(text.Length * times).Insert(0, text, times).ToString();

    /// <summary>A leaf that is used ten times in a group that is used ten times, and so on.</summary>
    private static string Tenfold(string leaf, int levels) => $"<defs><g id=\"l0\">{leaf}</g>" + string.Concat(Enumerable.Range(1, levels).Select(i => $"<g id=\"l{i}\">{Many($"<use href=\"#l{i - 1}\"/>", 10)}</g>")) + $"</defs><use href=\"#l{levels}\"/>";

    private const string Rect = "<rect width=\"9\" height=\"9\"/>";

    [Fact]
    public static void EntitiesAreNotRead()
    {
        const string says = "The SVG picture uses an entity, a short name such as &ns_svg; for a longer text. Entities can be made to use up memory, so NuxPdf does not read them. Save the picture anew as plain SVG, without the data of the drawing program.";
        string bomb = "<!ENTITY a \"ha\">" + string.Concat(Enumerable.Range('b', 9).Select(c => $"<!ENTITY {(char)c} \"{Many($"&{(char)(c - 1)};", 10)}\">"));
        Equal(says, Refused([.. Encoding.UTF8.GetBytes($"<!DOCTYPE svg [{bomb}]>"), .. Svg("<text>&j;</text>")]));
        string secret = Path.GetTempFileName();
        try
        {
            File.WriteAllText(secret, "SECRET");
            Equal(says, Refused([.. Encoding.UTF8.GetBytes($"<!DOCTYPE svg [<!ENTITY a SYSTEM \"{new Uri(secret)}\">]>"), .. Svg("<text>&a;</text>")]));
            // One that asks for a file and does not use it is drawn, and so is one that names the usual document type.
            Assert.NotNull(PdfImage.FromBytes([.. Encoding.UTF8.GetBytes($"<!DOCTYPE svg SYSTEM \"{new Uri(secret)}\">"), .. Svg("")]));
            // No other way leads to a file either: the picture says that it is not whole.
            string address = new Uri(secret).ToString();
            foreach (string body in new[] { $"<image width=\"9\" height=\"9\" href=\"{address}\"/>", $"<use href=\"{address}#a\"/>", $"<style>@import url({address});</style>", $"<xi:include xmlns:xi=\"http://www.w3.org/2001/XInclude\" href=\"{address}\" parse=\"text\"/>" })
                True(!Encoding.Latin1.GetString(Drawn(PdfImage.FromBytes(Svg(body))).ToArray()).Contains("SECRET"), body);
        }
        finally { File.Delete(secret); }
        // A lone & is a mistake of another kind.
        Assert.StartsWith("The SVG picture cannot be read, because it is not the XML that it should be", Refused(Svg("<text>a & b</text>")));
    }

    [Theory]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><g/></svg>", "does not say how large it is")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"0\" height=\"5\"><g/></svg>", "does not say how large it is")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"-3\" height=\"5\"><g/></svg>", "NuxPdf takes sizes from 0.001 to 1,000,000")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"1e7\" height=\"1e7\"><g/></svg>", "NuxPdf takes sizes from 0.001 to 1,000,000")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"1e-320\" height=\"1e-320\"><g/></svg>", "NuxPdf takes sizes from 0.001 to 1,000,000")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 1e-9 1e-9\"><g/></svg>", "NuxPdf takes sizes from 0.001 to 1,000,000")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"100000\" height=\"1\"><g/></svg>", "up to 10,000 times as long as they are wide")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 9 9\"><g></svg>", "not the XML that it should be")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 9 9\"><g/>", "not the XML that it should be")]
    [InlineData("<html><svg xmlns=\"http://www.w3.org/2000/svg\"/></html>", "it is a web page (HTML)")]
    [InlineData("<!DOCTYPE html><html><p>a&nbsp;b<svg></svg></html>", "it is a web page (HTML)")]
    [InlineData("<!doctype html>\n<html><meta charset=utf-8><svg></svg></html>", "it is a web page (HTML)")]
    [InlineData("<a><svg xmlns=\"http://www.w3.org/2000/svg\"/></a>", "it is XML, and its first element is not svg")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 9 9\"><path d=\"M0 0L1e9 1e9V0\"/></svg>", "thousands of times as large as the picture itself")]
    public static void WhatCannotBeDrawnSaysWhy(string file, string says) => Assert.Contains(says, Refused(Encoding.UTF8.GetBytes(file)));

    public static TheoryData<string, string> TooMuch() => new()
    {
        { Tenfold(Rect, 9), "draws more than 200,000 shapes" },
        { Tenfold("", 12), "draws more than 200,000 shapes" },
        { Tenfold("<path d=\"M0 0" + Many("h1", 5000) + "\"/>", 3), "500,000 lines and curves" },
        { "<path d=\"M0 0" + Many("h1", 500_001) + "\"/>", "500,000 lines and curves" },
        { Tenfold("<rect width=\"9\" height=\"9\" opacity=\".5\" stroke=\"red\"/>", 5), "draws more than" },
        { Many("<g>", 100) + Many("</g>", 100), "more than 100 elements inside one another" },
        { string.Concat(Enumerable.Range(0, 101).Select(i => $"<g id=\"a{i}\"><use href=\"#a{i + 1}\"/></g>")), "more than 100 elements inside one another, those that are used again included" },
        { Many("<g/>", 200_000), "more than 200,000 elements" },
        { Many("<g opacity=\".5\">", 17) + Rect + Many("</g>", 17), "more than 16 groups inside one another" },
        { "<mask id=\"a\">" + Rect + "</mask>" + Many("<g mask=\"url(#a)\">", 16) + Rect + Many("</g>", 16), "more than 16 groups inside one another" },
        { "<style>" + Many(".a{fill:red}", 5001) + "</style>", "more than 5,000 rules" },
        { "<style>" + Many("*{fill:red;stroke:blue}", 4000) + "</style>" + Many(Rect, 50_000), "far more work than it looks" },
        { "<defs><path id=\"a\" d=\"" + new string(' ', 1_000_000) + "\"/></defs>" + Many("<use href=\"#a\"/>", 100), "far more work than it looks" },
        { "<linearGradient id=\"a\">" + Many("<stop offset=\"1\"/>", 1002) + "</linearGradient><rect width=\"9\" height=\"9\" fill=\"url(#a)\"/>", "more than 1,000 colors" },
        { "<rect style=\"" + Many("font:9px a;", 700_000) + "\"/>", "far more work than it looks" },
        // A program that shows the PDF works out the colors for every point: these took one a minute.
        { "<linearGradient id=\"a\"><stop/><stop offset=\"1\" stop-color=\"red\"/></linearGradient>" + Many("<rect width=\"99\" height=\"99\" fill=\"url(#a)\"/>", 600), "500,000 lines and curves" },
        // A value that is gone through again for each choice in it: this one took 5 seconds.
        { "<defs><rect id=\"r\" style=\"fill:" + Many("var(--a, ", 19) + Many("light-darkvar", 60_000) + Many(")", 19) + "\"/></defs>" + Many("<use href=\"#r\"/>", 49), "far more work than it looks" },
        { "<!--" + new string(' ', 16 * 1024 * 1024) + "-->", "more than 16,777,216 bytes long" },
    };

    [Theory]
    [MemberData(nameof(TooMuch), DisableDiscoveryEnumeration = true)]
    public static void TooMuchIsRefused(string body, string says) => Assert.Contains(says, Refused(Svg(body)));

    [Fact]
    public static void WhatIsJustWithinTheLimitsIsDrawn()
    {
        foreach (string body in new[] { Many("<g>", 99) + Many("</g>", 99), Many("<g opacity=\".5\">", 16) + Rect + Many("</g>", 16), "<path d=\"M0 0" + Many("h1", 499_000) + "\"/>", Many(Rect, 90_000) })
        {
            var watch = Stopwatch.StartNew();
            Drawn(PdfImage.FromBytes(Svg(body))).ToArray();
            InTime(watch.Elapsed.TotalSeconds < 10, $"{body[..20]}... took {watch.Elapsed.TotalSeconds:0.0} s");
        }
        // As deep as it can be, a picture is within what PDF/A allows.
        var doc = new NuxPdf.Layout.Document { Title = "a", PdfA = PdfALevel.A2u };
        doc.AddSection().AddTable().AddRow("").Cells[0].AddImage(PdfImage.FromBytes(Svg(Many("<svg width=\"9\" height=\"9\">", 16) + Rect + Many("</svg>", 16))), 50, altText: "a");
        doc.ToArray();
    }

    /// <summary>Pictures with a hundred elements or parts in one another, in each way that something can be in itself.</summary>
    public static TheoryData<string> Deep() => new()
    {
        { Many("<g transform=\"rotate(1)\" clip-path=\"url(#c)\" style=\"transform-box:fill-box;transform-origin:center\">", 98) + Rect + Many("</g>", 98) },
        { Many("<g>", 98) + Rect + Many("</g>", 98) },
        { Many("<g opacity=\".9\">", 16) + Many("<g>", 80) + Rect + Many("</g>", 96) },
        { "<text>" + Many("<tspan>", 97) + "a" + Many("</tspan>", 97) + "</text>" },
        { string.Concat(Enumerable.Range(0, 98).Select(i => $"<g id=\"a{i}\"><use href=\"#a{i + 1}\"/></g>")) + $"<g id=\"a98\">{Rect}</g>" },
        { string.Concat(Enumerable.Range(0, 99).Select(i => $"<clipPath id=\"a{i}\" clip-path=\"url(#a{i + 1})\">{Rect}</clipPath>")) + "<rect width=\"9\" height=\"9\" clip-path=\"url(#a0)\"/>" },
        { string.Concat(Enumerable.Range(0, 8).Select(i => $"<mask id=\"a{i}\"><g mask=\"url(#a{i + 1})\">{Rect}</g></mask>")) + "<rect width=\"9\" height=\"9\" mask=\"url(#a0)\"/>" },
        { string.Concat(Enumerable.Range(0, 30).Select(i => $"<linearGradient id=\"a{i}\" href=\"#a{i + 1}\"/>")) + "<rect width=\"9\" height=\"9\" fill=\"url(#a0)\"/>" },
        { "<rect width=\"9\" height=\"9\" style=\"fill:" + Many("var(--a,", 1000) + "red" + Many(")", 1000) + "\"/>" },
        { "<style>" + Many("@media all{", 1000) + "rect{fill:red}" + Many("}", 1000) + "</style>" + Rect },
        { Many("<switch>", 98) + Rect + Many("</switch>", 98) },
        { Many("<svg width=\"9\" height=\"9\" overflow=\"visible\">", 98) + Rect + Many("</svg>", 98) },
    };

    /// <summary>
    /// A program ends without a word where its stack does: without the look at the stack, this ends the run of the tests. And whether a picture is taken, and what is said of one that
    /// is not, is the same on every thread (NUXPDF-271).
    /// </summary>
    [Theory]
    [MemberData(nameof(Deep), DisableDiscoveryEnumeration = true)]
    public static void AThreadWithASmallStackGetsTheSameAnswer(string body)
    {
        byte[] file = Svg("<clipPath id=\"c\" clipPathUnits=\"objectBoundingBox\"><rect width=\"1\" height=\"1\"/></clipPath>" + body);
        PdfImage? loaded = null;
        string answer = "";
        Assert.Null(On(SvgReader.StackOfItsOwn / 1024, () => answer = Answer(file, out loaded)));
        // From 128 KB on: with 64 KB, drawing groups within one another ran out of stack on Windows while .NET 11 had not optimized the code yet (30 December 2026).
        // Reading has a thread of its own where there is little, and drawing cannot, as a document is for one thread. No system gives a thread that little by itself.
        foreach (int size in new[] { 128, 160, 192, 256, 320, 400, 512 })
        {
            string here = "";
            Assert.Null(On(size, () => here = Answer(file, out _)));
            Equal(answer, here, $"with {size} KB of stack:");
            // Loaded elsewhere, and only drawn there: that needs little, and what was loaded does not fail later.
            if (loaded is not null) Assert.Null(On(size, () => Drawn(loaded).ToArray()));
        }
    }

    /// <summary>What a program gets for a picture: the reason why it is refused, or what is drawn.</summary>
    private static string Answer(byte[] file, out PdfImage? loaded)
    {
        loaded = null;
        try { loaded = PdfImage.FromBytes(file); }
        catch (PdfNotSupportedException e) { return e.Message; }
        return "drawn: " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Drawn(loaded).ToArray()));
    }

    /// <summary>Of a picture that is refused, the reason is the limit that is counted, whatever the thread has: how much stack is left differs from run to run.</summary>
    [Fact]
    public static void TheReasonDoesNotDependOnTheThread()
    {
        foreach (string file in Directory.GetFiles(Asset("svg"), "*.svg")) Assert.Null(On(256, () => Assert.NotNull(PdfImage.FromFile(file))));
        byte[] deep = Svg(Many("<g opacity=\".9\" transform=\"rotate(1)\" style=\"transform-box:fill-box\">", 15) + Many("<g transform=\"rotate(1)\" style=\"transform-box:fill-box\">", 80) + Rect + Many("</g>", 95));
        foreach (int size in new[] { 64, 160, 256, 1024, SvgReader.StackOfItsOwn / 1024 })
        {
            string? message = null;
            Assert.Null(On(size, () => message = Assert.Throws<PdfNotSupportedException>(() => PdfImage.FromBytes(deep)).Message));
            True(message!.StartsWith("The SVG picture draws more than 200,000 shapes", StringComparison.Ordinal), $"with {size} KB of stack: {message}");
        }
    }

    /// <summary>Does something on a thread with a stack of some kilobytes, and gives what went wrong, or null.</summary>
    private static Exception? On(int kilobytes, Action work)
    {
        Exception? wrong = null;
        var thread = new Thread(() =>
        {
            try { work(); }
            catch (Exception e) { wrong = e; }
        }, kilobytes * 1024);
        thread.Start();
        thread.Join();
        return wrong;
    }

    [Fact]
    public static void AStyleThatIsMadeToBeSlowIsNot()
    {
        foreach (string body in new[]
        {
            "<rect style=\"" + string.Concat(Enumerable.Range(0, 400_000).Select(i => $"q{i}:5;")) + "\"/>",
            "<style>@property" + Many("--a ", 1_000_000) + "</style>",
            "<style>@layer " + string.Join(",", Enumerable.Range(0, 1_000_000)) + ";</style>",
            "<style>" + Many("@media all{", 300_000) + "</style>",
            "<rect style=\"fill:" + Many("var(--a,", 1_000_000) + "\"/>",
        })
        {
            var watch = Stopwatch.StartNew();
            Drawn(PdfImage.FromBytes(Svg(body))).ToArray();
            InTime(watch.Elapsed.TotalSeconds < 10, $"{body[..20]}... took {watch.Elapsed.TotalSeconds:0.0} s");
        }
    }

    [Fact]
    public static void AProgramCanTakePhotosOnly()
    {
        const string says = "This is an SVG image, and this program takes only JPEG and PNG images. Convert it to PNG. To take SVG images too, the program sets PdfImageOptions.AllowSvg to true.";
        var photos = new PdfImageOptions { AllowSvg = false };
        True(PdfImageOptions.Default.AllowSvg && new PdfImageOptions().AllowSvg, "SVG images are taken where nothing else is said");
        // Refused before it is read: this one is damaged too.
        foreach (byte[] file in new[] { Svg(Rect), Svg("<g>"), [0xFF, 0xFE, .. Encoding.Unicode.GetBytes(Encoding.UTF8.GetString(Svg(Rect)))], [.. Encoding.UTF8.GetBytes("<!--" + Many("a license ", 1000) + "-->"), .. Svg(Rect)] })
        {
            Equal(says, Assert.Throws<PdfNotSupportedException>(() => PdfImage.FromBytes(file, photos)).Message);
            Equal(says, Assert.Throws<PdfNotSupportedException>(() => PdfImage.FromStream(new MemoryStream(file), photos)).Message);
        }
        var endless = new MemoryStream([.. Svg("")[..^6], .. new byte[10_000_000]]);
        Equal(says, Assert.Throws<PdfNotSupportedException>(() => PdfImage.FromStream(endless, photos)).Message);
        True(endless.Position < 1_000_000, $"{endless.Position:N0} bytes were read of a picture that is not taken");
        Assert.StartsWith("This is not a JPEG or PNG image, the only kinds that this program takes: it begins as a GIF image does.", Assert.Throws<PdfNotSupportedException>(() => PdfImage.FromBytes("GIF89a......"u8.ToArray(), photos)).Message);
        Assert.NotNull(PdfImage.FromFile(Asset("logo.png"), photos));
        Assert.NotNull(PdfImage.FromStream(File.OpenRead(Asset("logo.png")), photos));
    }

    [Fact]
    public static void AStreamThatIsNoPictureIsNotReadToItsEnd()
    {
        // What begins with < is looked at a little further, and no more.
        foreach (string start in new[] { "<html>", "GIF89a", "  \n<a" })
        {
            var stream = new MemoryStream([.. Encoding.UTF8.GetBytes(start), .. new byte[30_000_000]]);
            Assert.Contains("not a JPEG, PNG or SVG image", Assert.Throws<PdfNotSupportedException>(() => PdfImage.FromStream(stream)).Message);
            True(stream.Position < 1_000_000, $"{stream.Position:N0} bytes were read of what begins with {start}");
        }
        var endless = new MemoryStream([.. Svg("")[..^6], .. Enumerable.Repeat((byte)' ', 60_000_000)]);
        Assert.Contains("more than 16,777,216 bytes long", Assert.Throws<PdfNotSupportedException>(() => PdfImage.FromStream(endless)).Message);
        True(endless.Position < 40_000_000, $"{endless.Position:N0} bytes were read of a picture that is too long");
    }

    [Fact]
    public static void AnSvgFileCanBeginWithALongComment()
    {
        byte[] file = [.. Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?>\n<!--" + Many("a license ", 20_000) + "-->\n<!-- and more -->"), .. Svg(Rect)];
        Assert.NotNull(PdfImage.FromBytes(file));
        Assert.NotNull(PdfImage.FromStream(new MemoryStream(file)));
        Assert.NotNull(PdfImage.FromBytes([0xFF, 0xFE, .. Encoding.Unicode.GetBytes(Encoding.UTF8.GetString(file))]));
        // One that never ends, a few bytes at a time, is looked at a few times only.
        var watch = Stopwatch.StartNew();
        var slow = new FewBytes([.. "<!--"u8, .. new byte[20_000_000]]);
        Assert.Contains("not a JPEG, PNG or SVG image", Assert.Throws<PdfNotSupportedException>(() => PdfImage.FromStream(slow)).Message);
        InTime(watch.Elapsed.TotalSeconds < 5, $"a comment without an end took {watch.Elapsed.TotalSeconds:0.0} s");
        True(slow.Position < 18_000_000, $"{slow.Position:N0} bytes were read");
    }

    private sealed class FewBytes(byte[] data) : MemoryStream(data)
    {
        public override int Read(Span<byte> buffer) => base.Read(buffer[..Math.Min(buffer.Length, 500)]);
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, 500));
    }

    [Fact]
    public static void DamagedFilesAreDrawnOrRefused()
    {
        var files = Directory.GetFiles(Asset("svg"), "*.svg").Order(StringComparer.Ordinal).Select(File.ReadAllBytes).ToList();
        int drawn = 0;
        Parallel.For(0, 1500, seed =>
        {
            byte[] file = DamagedSvgs.Damage(files[seed % files.Count], new Random(seed));
            var watch = Stopwatch.StartNew();
            try
            {
                byte[] pdf = Drawn(PdfImage.FromBytes(file)).ToArray();
                if (seed % 10 == 0) PdfDocument.Open(pdf, new PdfOpenOptions { Strict = true });
                Interlocked.Increment(ref drawn);
            }
            catch (PdfNotSupportedException) { }
            catch (Exception e) { throw new Exception($"Seed {seed}: {e}"); }
            InTime(watch.Elapsed.TotalSeconds < 10, $"seed {seed} took {watch.Elapsed.TotalSeconds:0.0} s");
        });
        True(drawn is > 300 and < 1400, $"{drawn} of 1500 were drawn");
    }
}
