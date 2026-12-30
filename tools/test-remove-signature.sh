#!/usr/bin/env bash
# Tests tools/RemoveNuGetSignature.cs: it gives back, byte for byte, a package that was signed.
#   tools/test-remove-signature.sh <folder with the packages> <version>
# The signature here is a stand-in: an entry .signature.p7s put where NuGet puts its own, after the last file, and at
# the end of the list of files (https://github.com/NuGet/Home/wiki/Package-Signatures-Technical-Details). NuGet signs
# only with a certificate that the system trusts, which a test does not have.
set -euo pipefail

here=$(cd "$(dirname "$0")" && pwd)
packages=$(cd "$1" && pwd)
version=$2
work=$(mktemp -d)
trap 'rm -rf "${work:?}"' EXIT

python3 -I - "$work" "$packages"/*."$version".nupkg <<'PYTHON'
import struct, sys, zlib
from pathlib import Path

work = Path(sys.argv[1])
for path in map(Path, sys.argv[2:]):
    data = path.read_bytes()
    end = data.rfind(b"PK\x05\x06")
    count, size, start = struct.unpack("<HII", data[end + 10:end + 20])
    name, content = b".signature.p7s", b"a signature " * 500
    sizes = struct.pack("<IIIHH", zlib.crc32(content), len(content), len(content), len(name), 0)
    local = b"PK\x03\x04" + struct.pack("<HHHHH", 20, 0, 0, 0, 33) + sizes + name + content
    record = b"PK\x01\x02" + struct.pack("<HHHHHH", 20, 20, 0, 0, 0, 33) + sizes + struct.pack("<HHHII", 0, 0, 0, 0, start) + name
    signed = data[:start] + local + data[start:start + size] + record
    signed += data[end:end + 8] + struct.pack("<HHII", count + 1, count + 1, size + len(record), start + len(local)) + data[end + 20:]
    (work / path.name).write_bytes(signed)
PYTHON

# The program runs from a folder of its own, as somebody who has only that file runs it.
cp "$here/RemoveNuGetSignature.cs" "$work/"
cd "$work"
for package in "$work"/*.nupkg; do
  name=$(basename "$package")
  if cmp -s "$package" "$packages/$name"; then echo "FAIL: $name was not signed by the test" >&2; exit 1; fi
  dotnet run RemoveNuGetSignature.cs -- "$package" "$work/unsigned-$name" > /dev/null
  if ! cmp -s "$work/unsigned-$name" "$packages/$name"; then
    echo "FAIL: $name without its signature is not the file that was signed" >&2
    exit 1
  fi
done

# What it must refuse: a package without a signature, and a file that is no package.
first="$work/unsigned-NuxPdf.$version.nupkg"
if dotnet run RemoveNuGetSignature.cs -- "$first" "$work/again" > /dev/null 2> "$work/said" || ! grep -q "has no signature" "$work/said"; then
  echo "FAIL: a package without a signature was not refused as such" >&2
  exit 1
fi
if dotnet run RemoveNuGetSignature.cs -- "$work/RemoveNuGetSignature.cs" "$work/again" > /dev/null 2> "$work/said" || ! grep -q "not a zip file" "$work/said"; then
  echo "FAIL: a file that is no zip file was not refused as such" >&2
  exit 1
fi

echo "The signature comes off, and what is left is the package as it was."
