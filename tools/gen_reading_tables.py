"""Generates src/NuxPdf/Reading/Tables, which page.ReadText() needs for some files, from data that Adobe publishes.

The sources, whose notices are in THIRD-PARTY-NOTICES.md:
  https://github.com/adobe-type-tools/mapping-resources-pdf, commit 2dd5e53fb74a01718b9dfd448a0d1cce6fff2aa5 (release 20230118):
    pdf2unicode/Adobe-CNS1-UCS2, Adobe-GB1-UCS2, Adobe-Japan1-UCS2, Adobe-Korea1-UCS2, Adobe-KR-UCS2
  https://github.com/adobe-type-tools/agl-aglfn, commit 4036a9ca80a62f64f9de4f7321a9a045ad0ecfd6 (table version 2.0): glyphlist.txt, zapfdingbats.txt
  Core14_AFMs.zip, once at http://www.adobe.com/content/dam/Adobe/en/devnet/font/pdfs/Core14_AFMs.zip and now in the Internet Archive
    (https://web.archive.org/web/20110531173837/ and that address), SHA-256 8c892c3c49553cfd2d2a27c4495b4bb12e2875115be7fd127ed3876df19d8654:
    Symbol.afm, ZapfDingbats.afm

Usage: python3 -I gen_reading_tables.py <folder with these files> <src/NuxPdf/Reading/Tables>

What it writes, each packed with zlib:
  <collection>.bin  How many glyph numbers there are and how many of them stand for several units of UTF-16, 4 bytes each; for each number its
                    character less that of the number before, first all low bytes and then all high ones, 0 for none; then the several: the
                    number, how many units, the units. All with the high byte first.
  names.bin         "name;0041 0042" lines, sorted, of both lists of names, and one line "=Symbol" or "=ZapfDingbats" with 224 widths from code 32 on.
"""
import re
import struct
import sys
import zlib
from pathlib import Path

source, target = Path(sys.argv[1]), Path(sys.argv[2])
target.mkdir(parents=True, exist_ok=True)


def units(text):
    return [int(text[i:i + 4], 16) for i in range(0, len(text), 4)]


def collection(name):
    text = (source / f"Adobe-{name}-UCS2").read_text("latin-1")
    found = {}
    for kind, body in re.findall(r"begin(bfchar|bfrange)(.*?)endbf", text, re.S):
        if kind == "bfchar":
            for cid, to in re.findall(r"<([0-9a-fA-F]+)>\s*<([0-9a-fA-F]+)>", body):
                found[int(cid, 16)] = units(to)
        else:
            assert "[" not in body
            for first, last, to in re.findall(r"<([0-9a-fA-F]+)>\s*<([0-9a-fA-F]+)>\s*<([0-9a-fA-F]+)>", body):
                start = units(to)
                for cid in range(int(first, 16), int(last, 16) + 1):
                    found[cid] = start[:-1] + [start[-1] + cid - int(first, 16)]
    # What stands for the replacement character, or for private use, says nothing.
    found = {cid: to for cid, to in found.items() if to not in ([0xFFFD], [0]) and not (len(to) == 1 and 0xE000 <= to[0] <= 0xF8FF)}
    count = max(found) + 1
    several = {cid: to for cid, to in found.items() if len(to) > 1}
    low, high, before = bytearray(), bytearray(), 0
    for cid in range(count):
        value = found[cid][0] if cid in found and cid not in several else 0
        step = (value - before) & 0xFFFF
        low.append(step & 255)
        high.append(step >> 8)
        before = value
    data = struct.pack(">II", count, len(several)) + low + high
    for cid, to in sorted(several.items()):
        data += struct.pack(f">HB{len(to)}H", cid, len(to), *to)
    write(name, data)
    print(f"{name}: {len(found)} of {count} numbers, {len(several)} of them with several units")


def write(name, data):
    packed = zlib.compress(data, 9)
    (target / f"{name}.bin").write_bytes(packed)
    print(f"  {name}.bin: {len(packed):,} bytes, {len(data):,} unpacked")


for each in ("CNS1", "GB1", "Japan1", "Korea1", "KR"):
    collection(each)

lines = {}
for file in ("zapfdingbats.txt", "glyphlist.txt"):
    for line in (source / file).read_text("ascii").splitlines():
        if line and not line.startswith("#"):
            name, to = line.split(";")
            if not all(0xE000 <= int(part, 16) <= 0xF8FF for part in to.split()):
                lines[name] = to
text = "".join(f"{name};{to}\n" for name, to in sorted(lines.items()))
for font in ("Symbol", "ZapfDingbats"):
    widths = [0] * 224
    for code, width in re.findall(r"^C (\d+) ; WX (\d+) ;", (source / "afm" / f"{font}.afm").read_text("latin-1"), re.M):
        widths[int(code) - 32] = int(width)
    text += f"={font};{' '.join(map(str, widths))}\n"
print(f"{len(lines)} names")
write("names", text.encode("ascii"))
