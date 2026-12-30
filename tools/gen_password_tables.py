"""Writes src/NuxPdf/Security/Tables/SaslPrep.bin from the Unicode data that Python has. Run it from the root of the repository.

The file is packed with zlib. It is text in UTF-8 of three lines:
  what each character stands for under compatibility decomposition (NFKD): the character, what it stands for, a tab;
  the pairs that are written as one character: first, second, the one;
  the marks and their combining classes: the mark, the character of number 256 + class.
Hangul is not in it: its syllables are worked out.
"""
import sys
import unicodedata as u
import zlib

apart, pairs, marks = [], [], []
for c in range(0x110000):
    if 0xD800 <= c < 0xE000 or 0xAC00 <= c <= 0xD7A3:
        continue
    one = chr(c)
    if u.normalize('NFKD', one) != one:
        apart.append(one + u.normalize('NFKD', one) + '\t')
    parts = u.decomposition(one)
    if parts and '<' not in parts and len(parts.split()) == 2 and u.normalize('NFC', one) == one:
        pairs.append(''.join(chr(int(part, 16)) for part in parts.split()) + one)
    if u.combining(one):
        marks.append(one + chr(256 + u.combining(one)))
text = '\n'.join(''.join(part) for part in (apart, pairs, marks))
assert text.count('\n') == 2 and text.count('\t') == len(apart)
packed = zlib.compress(text.encode(), 9)
open('src/NuxPdf/Security/Tables/SaslPrep.bin', 'wb').write(packed)
print(f'Unicode {u.unidata_version}: {len(apart)} decompositions, {len(pairs)} pairs, {len(marks)} marks, {len(packed)} bytes', file=sys.stderr)
