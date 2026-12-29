using System.Text;

/// <summary>Damages SVG files, for the tests and for tools/PdfFuzzer. A seed and a file always make the same damage.</summary>
internal static class DamagedSvgs
{
    // What stands where in an SVG file means something, and what is too large, too small, itself or nothing is worth a try in each place.
    private static readonly string[] Values = ["", " ", "0", "-1", "1e9", "-1e9", "1e30", "1e308", "1e-30", "1e-308", "NaN", ".5", "50%", "200%", "1e9%", "9em", "none", "inherit", "url(#a)", "url(#c)", "url(#g)", "url(", "#a", "#", "currentColor", "rgb(", "hsl(1e9,1%,1%)",
        "objectBoundingBox", "userSpaceOnUse", "scale(0)", "scale(1e9)", "scale(1e-9)", "rotate(1e30)", "matrix(1 1 1 1 0 0)", "skewX(90)", "M0 0", "M0 0a1e-30 1e30 0 1 1 1 1", "M0 0L1e8 1e8", "M0 0c1 1 1 1 1 1z", "M1 1zzzz", "1 2 3 4", "0 0 0 0", "0 0 1e-9 1", "a b c", "data:image/png;base64,iVBORw0KGgo=", "data:,", "\u0645\u0644", "\u6f22", "&amp;", "url(#m)", "italic 9px x"];
    private static readonly string[] Names = ["transform", "clip-path", "mask", "fill", "stroke", "opacity", "href", "id", "class", "style", "d", "points", "x", "y", "width", "height", "r", "rx", "viewBox", "preserveAspectRatio", "font-size", "font", "stroke-width", "stroke-dasharray", "dx", "dy", "offset", "gradientTransform", "gradientUnits", "clipPathUnits", "maskUnits", "display", "color", "letter-spacing", "text-anchor", "overflow"];

    public static byte[] Damage(byte[] file, Random random)
    {
        string text = Encoding.UTF8.GetString(file);
        for (int times = random.Next(1, 6); times > 0; times--) text = Once(text, random);
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        // Now and then the bytes themselves.
        if (random.Next(20) == 0 && bytes.Length > 0) bytes[random.Next(bytes.Length)] = (byte)random.Next(256);
        if (random.Next(40) == 0) bytes = bytes[..random.Next(bytes.Length + 1)];
        return bytes;
    }

    private static string Once(string text, Random random)
    {
        string value = Values[random.Next(Values.Length)];
        var tags = Places(text, '<').Where(at => at + 1 < text.Length && char.IsLetter(text[at + 1])).ToList();
        var quotes = Places(text, '"');
        switch (random.Next(8))
        {
            // Another value for an attribute.
            case 0 or 1 or 2 when quotes.Count > 1:
                int open = random.Next(quotes.Count / 2) * 2;
                return text[..(quotes[open] + 1)] + value + text[quotes[open + 1]..];
            // One attribute more.
            case 3 or 4 when tags.Count > 0:
                int tag = tags[random.Next(tags.Count)], end = tag + 1;
                while (end < text.Length && char.IsLetter(text[end])) end++;
                return text[..end] + $" {Names[random.Next(Names.Length)]}=\"{value}\"" + text[end..];
            // An element of another name.
            case 5 when tags.Count > 1:
                int one = tags[random.Next(tags.Count)], other = tags[random.Next(tags.Count)], stop = other + 1, last = one + 1;
                while (stop < text.Length && char.IsLetter(text[stop])) stop++;
                while (last < text.Length && char.IsLetter(text[last])) last++;
                return text[..one] + text[other..stop] + text[last..];
            // A piece again somewhere else.
            case 6 when text.Length > 10:
                int from = random.Next(text.Length), length = Math.Min(random.Next(300), text.Length - from);
                return text.Insert(random.Next(text.Length), text.Substring(from, length));
            // A number changed.
            default:
                if (text.Length == 0) return value;
                int at = random.Next(text.Length);
                while (at < text.Length - 1 && !char.IsAsciiDigit(text[at])) at++;
                return text[..at] + "0123456789.-e%"[random.Next(14)] + text[(at + 1)..];
        }
    }

    private static List<int> Places(string text, char of) => [.. Enumerable.Range(0, text.Length).Where(i => text[i] == of)];
}
