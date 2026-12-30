#!/usr/bin/env python3
"""Makes src/NuxPdf.Fonts/CousineSigns.cs: the six signs of money that Cousine lacks, from Arimo, as wide as every character of Cousine.

Reads the font files in src/NuxPdf.Fonts/fonts and needs nothing but Python. Run it from the root of the repository after the fonts are renewed.
Each outline is made as much smaller as the digits of Cousine are lower than those of Arimo. One that is still wider than a
character of Cousine is also made narrower, and a narrower one is put in the middle. The programs for small sizes
(hinting) are left out: they are for the outlines as they were.
"""
import struct

SIGNS = "\u20B8\u20B9\u20BA\u20BC\u20BD\u20BE"
STYLES = ["Regular", "Bold", "Italic", "BoldItalic"]
FONTS = "src/NuxPdf.Fonts/fonts/"


class Font:
    def __init__(self, name):
        self.d = d = open(FONTS + name + ".ttf", "rb").read()
        self.t = {d[at:at + 4].decode(): struct.unpack(">I", d[at + 8:at + 12])[0] for at in range(12, 12 + 16 * self.u16(4), 16)}
        assert self.u16(self.t["head"] + 18) == 2048
        self.long = self.u16(self.t["head"] + 50) == 1
        self.metrics = self.u16(self.t["hhea"] + 34)

    def u16(self, at):
        return struct.unpack(">H", self.d[at:at + 2])[0]

    def glyph(self, sign):
        c, cmap = ord(sign), self.t["cmap"]
        for i in range(self.u16(cmap + 2)):
            s = cmap + struct.unpack(">I", self.d[cmap + 8 + 8 * i:cmap + 12 + 8 * i])[0]
            if self.u16(s) != 4:
                continue
            n = self.u16(s + 6)  # twice the number of segments
            for k in range(0, n, 2):
                end, start, delta, at = s + 14 + k, s + 16 + n + k, s + 16 + 2 * n + k, s + 16 + 3 * n + k
                if self.u16(start) <= c <= self.u16(end):
                    if self.u16(at) == 0:
                        return (c + self.u16(delta)) & 0xFFFF
                    g = self.u16(at + self.u16(at) + 2 * (c - self.u16(start)))
                    return (g + self.u16(delta)) & 0xFFFF if g else 0
        return 0

    def advance(self, g):
        return self.u16(self.t["hmtx"] + 4 * min(g, self.metrics - 1))

    def outline(self, g):
        """The ends of the contours and the points of a glyph that is not made of others: (x, y, on the curve)."""
        loca = self.t["loca"]
        at = self.t["glyf"] + (struct.unpack(">I", self.d[loca + 4 * g:loca + 4 * g + 4])[0] if self.long else 2 * self.u16(loca + 2 * g))
        contours = struct.unpack(">h", self.d[at:at + 2])[0]
        assert contours > 0
        ends = [self.u16(at + 10 + 2 * i) for i in range(contours)]
        p = at + 10 + 2 * contours
        p += 2 + self.u16(p)
        flags = []
        while len(flags) <= ends[-1]:
            f = self.d[p]
            p += 1
            flags.append(f)
            if f & 8:
                flags += [f] * self.d[p]
                p += 1
        axes = []
        for short, same in ((2, 16), (4, 32)):
            value, values = 0, []
            for f in flags:
                if f & short:
                    value += self.d[p] if f & same else -self.d[p]
                    p += 1
                elif not f & same:
                    value += struct.unpack(">h", self.d[p:p + 2])[0]
                    p += 2
                values.append(value)
            axes.append(values)
        return ends, [(x, y, f & 1) for x, y, f in zip(*axes, flags)]


def packed(ends, points):
    flags, xs, ys, before = b"", b"", b"", (0, 0)
    for x, y, on in points:
        f = on
        for axis, short, same in ((0, 2, 16), (1, 4, 32)):
            move = (x, y)[axis] - before[axis]
            if move == 0:
                f |= same
                more = b""
            elif abs(move) < 256:
                f |= short | (same if move > 0 else 0)
                more = bytes([abs(move)])
            else:
                more = struct.pack(">h", move)
            if axis == 0:
                xs += more
            else:
                ys += more
        flags += bytes([f])
        before = (x, y)
    left, right = min(p[0] for p in points), max(p[0] for p in points)
    low, high = min(p[1] for p in points), max(p[1] for p in points)
    return struct.pack(">hhhhh", len(ends), left, low, right, high) + b"".join(struct.pack(">H", e) for e in ends) + b"\0\0" + flags + xs + ys


lines = []
for style in STYLES:
    arimo, cousine = Font("Arimo-" + style), Font("Cousine-" + style)
    digits = [max(p[1] for p in font.outline(font.glyph("0"))[1]) for font in (cousine, arimo)]
    smaller, width = digits[0] / digits[1], cousine.advance(cousine.glyph("0"))
    lines.append(f'        ["Cousine-{style}"] =\n        [')
    for sign in SIGNS:
        assert cousine.glyph(sign) == 0
        g = arimo.glyph(sign)
        across = min(smaller, width / arimo.advance(g))
        beside = (width - arimo.advance(g) * across) / 2
        ends, points = arimo.outline(g)
        made = packed(ends, [(round(x * across + beside), round(y * smaller), on) for x, y, on in points])
        print(style, sign, f"height {smaller:.3f}, width {across:.3f}, {len(made)} bytes")
        lines.append(f'            (0x{ord(sign):04X}, "{made.hex().upper()}"),')
    lines.append("        ],")

with open("src/NuxPdf.Fonts/CousineSigns.cs", "w", encoding="utf-8", newline="\n") as out:
    out.write("""// Made by tools/gen_cousine_signs.py from the Arimo font files. Do not change it by hand.
// The outlines are Copyright 2020 The Arimo Project Authors (https://github.com/googlefonts/arimo), changed in size and width,
// and are under the SIL Open Font License, Version 1.1, as Arimo is.
namespace NuxPdf.Fonts;

/// <summary>The signs of money that Cousine lacks and Arimo has, as wide as every character of Cousine: a glyph of a TrueType font for each.</summary>
internal static class CousineSigns
{
    /// <summary>The characters and glyphs to add to a font file, or none.</summary>
    public static IReadOnlyList<(int Character, byte[] Glyph)> For(string name) =>
        Glyphs.TryGetValue(name, out var its) ? [.. its.Select(one => (one.Character, Convert.FromHexString(one.Glyph)))] : [];

    private static readonly Dictionary<string, (int Character, string Glyph)[]> Glyphs = new()
    {
""" + "\n".join(lines) + "\n    };\n}\n")
