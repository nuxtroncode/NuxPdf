using System.Text;
using static NuxPdf.PdfWarningLog;

namespace NuxPdf.Imaging.Vector;

// Text, and pictures of dots.
internal sealed partial class SvgReader
{
    private void Text(SvgElement element, SvgMatrix at, Style style, View view, List<SvgItem> to)
    {
        // Text can give a place to every letter, but not to more than this.
        const int mostPlaces = 10_000;
        double? x = 0;
        double y = 0, dx = 0, dy = 0, anchor = 0;
        var runs = new List<SvgRun>();
        // The text of the last run, which can come in many pieces.
        var last = new StringBuilder();
        bool spaceBefore = true, starts = true, first = true, begins = true;
        Part(element, style, null, 0);
        Finish();
        // The blank at the end does not count.
        if (runs.Count > 0 && !style.Preserve) runs[^1] = runs[^1] with { Text = runs[^1].Text.TrimEnd(' ') };
        End();

        void Finish()
        {
            if (last.Length > 0) runs[^1] = runs[^1] with { Text = last.ToString() };
            last.Clear();
        }

        void End()
        {
            Finish();
            runs.RemoveAll(run => run.Text.Length == 0);
            if (runs.Count > 0)
            {
                Count(0, runs.Count);
                double size = at.Size;
                InReach((x ?? 0) * size, at.E, at.F, at.A / size, at.B / size, at.C / size, at.D / size);
                foreach (var run in runs) InReach(run.Size * size * run.Text.Length, run.Before * size, run.Y * size, run.Spacing * size * run.Text.Length);
                to.Add(new SvgText(at, x, anchor, [.. runs], style.FromRight));
            }
            runs.Clear();
            starts = true;
        }

        void Part(SvgElement e, Style s, Places? outer, int depth)
        {
            SvgFile.HasRoom();
            List<double> Read(string name, double whole) => Lengths(e[name], whole, s.FontSize, mostPlaces);
            if (Lengths(e["rotate"], 0, 0, mostPlaces).Exists(one => one != 0)) LeaveOut("letters that are turned one by one (rotate)");
            if (e["textLength"] is not null) LeaveOut("text that is stretched to a length (textLength)");
            var places = new Places(Read("x", view.Width), Read("y", view.Height), Read("dx", view.Width), Read("dy", view.Height), outer);
            foreach (var child in e.Children)
            {
                if (child.Name is "tspan" or "a")
                {
                    if (!IsForAll(child)) continue;
                    Count();
                    var inner = StyleOf(child, s, view);
                    if (inner.None || depth >= SvgFile.MostDepth) continue;
                    Tell(inner, Where.Drawn);
                    if (inner.Clip is not null || inner.Mask is not null) LeaveOut("parts of a text that are cut out or masked by themselves (clip-path, mask)");
                    Part(child, inner, places, depth + 1);
                }
                else if (child.Name == "textPath") LeaveOut("text along a line (textPath)");
                if (child.Name != "#text") continue;
                string text = Blanks(InLetters(child.Text, s.Letters, begins), s.Preserve);
                Count(text.Length / 4, 0);
                if (child.Text.Length > 0) begins = !char.IsLetter(child.Text[^1]);
                int at = 0, start = 0;
                // The letters that a place is given for, here or by what this is in.
                foreach (var rune in text.EnumerateRunes())
                {
                    if (!places.HasMore) break;
                    Count(1, 0);
                    Add(text[start..at], s);
                    start = at;
                    Place(places);
                    at += rune.Utf16SequenceLength;
                }
                Add(text[start..], s);
            }
        }

        // A place begins a line of its own, which has its own middle and end.
        void Place(Places places)
        {
            double? left = places.Next(0), down = places.Next(1);
            if (left is not null || down is not null)
            {
                End();
                x = left ?? (first ? 0 : null);
                // The room behind the last word is of no use for a word that says where it stands.
                if (left is not null) dx = 0;
            }
            first = false;
            y = down ?? y;
            dx += places.Next(2) ?? 0;
            dy += places.Next(3) ?? 0;
            for (var one = places; one is not null; one = one.Outer) one.Letter++;
        }

        string Blanks(string text, bool preserve)
        {
            var kept = new StringBuilder(text.Length);
            foreach (char c in text)
            {
                bool blank = c is ' ' or '\t' or '\r' or '\n';
                if (blank && spaceBefore && !preserve) continue;
                kept.Append(blank ? ' ' : c);
                spaceBefore = blank;
            }
            return kept.ToString();
        }

        void Add(string text, Style s)
        {
            // The space of a blank that is wider stands before the word behind it.
            int from = 0;
            double wider = s.WordSpacing * (s.WordSpacingIsShare ? s.FontSize : 1);
            if (wider != 0)
                for (int blank; (blank = text.IndexOf(' ', from)) >= 0; from = blank + 1)
                {
                    Count();
                    Run(text[from..(blank + 1)], s);
                    dx += wider;
                }
            Run(text[from..], s);
        }

        void Run(string text, Style s)
        {
            if (text.Length == 0) return;
            first = false;
            if (starts)
            {
                (anchor, starts) = (s.Anchor switch { "middle" => 0.5, "end" => s.FromRight ? 0 : 1, _ => s.FromRight ? 1 : 0 }, false);
                if (x is not null) (x, dx) = (x + dx, 0);
            }
            (y, dy) = (y + dy, 0);
            double fades = ReferenceEquals(s, style) ? 1 : s.Opacity;
            var fill = s.Hidden ? null : _asArea ? new(PdfColor.Black, 1) : Painted(s.Fill, s, s.FillOpacity * fades, at, view, new(0, 0, 1, 1));
            if (!s.Hidden && !_asArea && s.StrokeWidth > 0 && Painted(s.Stroke, s, s.StrokeOpacity * fades, at, view, new(0, 0, 1, 1)) is { } outline)
            {
                LeaveOut(fill is null ? "the outline of letters that have nothing else, which are filled with its color (stroke on text)" : "the outline of letters (stroke on text)");
                fill ??= outline;
            }
            if (fill?.Gradient is { } gradient)
            {
                LeaveOut("a gradient in letters, which have its middle color");
                var middle = gradient.Stops[gradient.Stops.Count / 2];
                fill = new(middle.Color, middle.Opacity * fill.Opacity);
            }
            if (fill is not null) Tell(s, Where.Text);
            // What cannot be seen still takes its room.
            fill ??= new(PdfColor.Black, 0);
            if (!(s.FontSize > 0)) return;
            var (family, bold, italic) = FamilyOf(s);
            var run = new SvgRun("", family, bold || s.Bold, italic || s.Italic, s.FontSize, s.Spacing * (s.SpacingIsShare ? s.FontSize : 1), dx, y, fill);
            if (runs.Count == 0 || dx != 0 || runs[^1] with { Before = 0 } != run)
            {
                Finish();
                runs.Add(run);
            }
            last.Append(text);
            dx = 0;
        }
    }

    /// <summary>The places that an element of text gives its letters. Those of the elements within count more, and take one of these all the same (SVG 1.1, 10.5).</summary>
    private sealed class Places(List<double> x, List<double> y, List<double> dx, List<double> dy, Places? outer)
    {
        private readonly List<double>[] _all = [x, y, dx, dy];
        private readonly int _count = Math.Max(Math.Max(x.Count, y.Count), Math.Max(dx.Count, dy.Count));
        // Without any of its own it is passed over, however many there are in one another.
        public Places? Outer { get; } = outer is { HasMore: true } ? outer : null;
        /// <summary>The letter that is next.</summary>
        public int Letter;
        public bool HasMore => Letter < _count || Outer is { HasMore: true };

        public double? Next(int which)
        {
            for (var one = this; one is not null; one = one.Outer)
                if (one.Letter < one._all[which].Count) return one._all[which][one.Letter];
            return null;
        }
    }

    /// <summary>Letters as text-transform asks for them (CSS Text 3, 2.1).</summary>
    /// <param name="text">The text.</param>
    /// <param name="how">What is asked for.</param>
    /// <param name="begins">Whether it begins a word, and does not go on with one.</param>
    private static string InLetters(string text, string how, bool begins)
    {
        if (how == "uppercase") return text.Replace("\u00DF", "SS", StringComparison.Ordinal).ToUpperInvariant();
        if (how == "lowercase") return text.ToLowerInvariant();
        if (how != "capitalize") return text;
        var all = text.ToCharArray();
        for (int i = 0; i < all.Length; i++) if (i == 0 ? begins : !GoesOn(i - 1)) all[i] = char.ToUpperInvariant(all[i]);
        return new(all);

        // A word goes on behind a sign that can stand in one, as in "it's" (Unicode, Annex 29).
        bool GoesOn(int at) => char.IsLetterOrDigit(text[at]) || text[at] == '_' || char.IsSurrogate(text[at]) || char.GetUnicodeCategory(text[at]) == System.Globalization.UnicodeCategory.NonSpacingMark || at > 0 && text[at] is '.' or '\'' or '\u2019' && char.IsLetterOrDigit(text[at - 1]);
    }

    private readonly Dictionary<string, (PdfFontFamily Family, bool Bold, bool Italic)> _families = new(StringComparer.Ordinal);
    private readonly SortedSet<string> _fontsUsed = new(StringComparer.Ordinal);

    /// <summary>The first family of the list that there is: one that was given with the file, or one of the three that come with NuxPdf for those that are as wide.</summary>
    private (PdfFontFamily Family, bool Bold, bool Italic) FamilyOf(Style s)
    {
        if (_families.TryGetValue(s.Families, out var known)) return known;
        string? wanted = null;
        PdfFontFamily? found = null;
        bool bold = false, italic = false;
        foreach (string one in s.Families.Split(',', 20, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            string name = one.Trim('\'', '"', ' ');
            if (name.Length == 0) continue;
            if (_options.Fonts?.TryGetFamily(name, out found) == true) break;
            // One that is in the file itself is another font, whatever its name.
            if (_file.OwnFonts.Contains(name))
            {
                wanted ??= Readable(name);
                continue;
            }
            // Some programs write the name that the file of the font has for programs, such as Arial-BoldMT.
            int dash = name.LastIndexOf('-');
            string style = dash > 0 ? name[(dash + 1)..].ToLowerInvariant() : "", plain = name;
            if (style.EndsWith("mt", StringComparison.Ordinal)) style = style[..^2];
            bool ofFile = style is "bold" or "italic" or "oblique" or "bolditalic" or "boldoblique" or "regular" or "roman";
            if (ofFile)
            {
                plain = name[..dash];
                if (wanted is null) (bold, italic) = (style.StartsWith("bold", StringComparison.Ordinal), style.EndsWith("italic", StringComparison.Ordinal) || style.EndsWith("oblique", StringComparison.Ordinal));
                if (_options.Fonts?.TryGetFamily(plain, out found) == true) break;
            }
            found = plain.ToLowerInvariant() switch
            {
                "arial" or "arialmt" or "helvetica" or "arimo" or "liberation sans" or "sans-serif" or "system-ui" => PdfFontFamily.Arimo,
                "times" or "times new roman" or "timesnewroman" or "timesnewromanps" or "timesnewromanpsmt" or "tinos" or "liberation serif" or "serif" => PdfFontFamily.Tinos,
                "courier" or "courier new" or "couriernew" or "couriernewps" or "couriernewpsmt" or "cousine" or "liberation mono" or "monospace" => PdfFontFamily.Cousine,
                _ => null,
            };
            if (found is not null) break;
            wanted ??= Readable(name);
        }
        // Browsers have one with serifs for text that names none.
        found ??= wanted is null ? PdfFontFamily.Tinos : PdfFontFamily.Arimo;
        if (wanted is not null) _fontsUsed.Add($"the font {wanted} is not there, {found.Name} is used");
        return _families[s.Families] = (found, bold, italic);

        static string Readable(string name) => string.Concat((name.Length > 60 ? name[..60] : name).Where(c => !char.IsControl(c)));
    }

    // ---- pictures of dots -------------------------------------------------------------------

    private readonly Dictionary<string, PdfImage?> _images = new(StringComparer.Ordinal);
    // What of the limits the pictures so far have left: together they take no more than one picture may.
    private long _pixelsLeft, _bytesLeft;

    private void Image(SvgElement e, SvgMatrix at, Style s, View view, List<SvgItem> to)
    {
        if (s.Hidden || e.Reference is not { } from) return;
        if (!from.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) { LeaveOut("pictures that are in another file (image)"); return; }
        if (!e.Picture.Known)
        {
            bool tooMany = _images.Count >= MostImages && !_images.ContainsKey(from);
            e.Picture = (true, tooMany ? null : Load(from), tooMany);
        }
        if (e.Picture.IsOneTooMany) { LeaveOut(Say($"pictures of dots beyond the first {MostImages} (image)")); return; }
        if (e.Picture.Image is not { } image) { LeaveOut("a picture that is no JPEG or PNG, is damaged, or is beyond the limits together with the others (image)"); return; }
        double? across = Length(Placed(e, "width"), view.Width, s.FontSize), down = Length(Placed(e, "height"), view.Height, s.FontSize);
        // Of the two, one alone gives the other.
        double ratio = (double)image.PixelWidth / image.PixelHeight, w = across ?? down * ratio ?? image.PixelWidth, h = down ?? across / ratio ?? image.PixelHeight;
        if (!(w > 0 && h > 0)) return;
        var place = at.Of(SvgMatrix.Move(Length(Placed(e, "x"), view.Width, s.FontSize) ?? 0, Length(Placed(e, "y"), view.Height, s.FontSize) ?? 0));
        string? how = e["preserveAspectRatio"];
        var whole = place.Of(Fit(new(0, 0, image.PixelWidth, image.PixelHeight), how, w, h)).Of(SvgMatrix.Scale(image.PixelWidth, image.PixelHeight));
        InReach(whole.A, whole.B, whole.C, whole.D, whole.E, whole.F);
        SvgItem item = new SvgImage(image, whole);
        if (how?.TrimEnd().EndsWith("slice", StringComparison.Ordinal) == true) item = new SvgGroup([item], [(Rectangle(0, 0, w, h).Write(place), false)]);
        to.Add(item);
    }

    /// <summary>The picture in the address of an image element, or null for one that cannot be shown.</summary>
    private PdfImage? Load(string from)
    {
        if (_images.TryGetValue(from, out var known)) return known;
        PdfImage? image = null;
        int comma = from.IndexOf(',');
        if (comma > 0 && from.AsSpan(0, comma).EndsWith(";base64", StringComparison.OrdinalIgnoreCase) && _pixelsLeft > 0 && _bytesLeft > 0)
        {
            var limits = new PdfImageOptions { MaxPixels = _pixelsLeft, MaxDecodedSize = _bytesLeft };
            try
            {
                byte[] data = Convert.FromBase64String(from[(comma + 1)..]);
                // One that turns out to be damaged was work too.
                if (data.Length > PngReader.HeaderEnd && data[0] == 0x89 && !PngReader.IsBeyond(data, limits)) _bytesLeft -= PngReader.DecodedSize(data);
                if (!SvgFile.IsSvg(data)) image = PdfImage.FromBytes(data, limits);
                if (image is not null) _pixelsLeft -= (long)image.PixelWidth * image.PixelHeight;
            }
            catch (FormatException) { }
            catch (PdfNotSupportedException) { }
        }
        return _images[from] = image;
    }
}
