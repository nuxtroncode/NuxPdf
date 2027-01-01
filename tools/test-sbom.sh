#!/usr/bin/env bash
# Tests tools/sbom.py against the packages of a build: the lists it writes, and what it must refuse.
#   tools/test-sbom.sh <folder with the packages> <version>
set -euo pipefail

here=$(cd "$(dirname "$0")" && pwd)
packages=$1
version=$2
work=$(mktemp -d)
trap 'rm -rf "${work:?}"' EXIT

python3 "$here/sbom.py" "$packages" "$work/first" --created 2026-01-31T12:00:00Z > /dev/null
python3 "$here/sbom.py" "$packages" "$work/second" --created 2026-01-31T12:00:00Z > /dev/null
if ! diff -r "$work/first" "$work/second"; then
  echo "FAIL: the same packages gave two different lists" >&2
  exit 1
fi

# The lists against the packages themselves, read here once more.
python3 -I - "$packages" "$work/first" "$version" "$here/packages.txt" <<'PYTHON'
import hashlib, json, sys, zipfile
from pathlib import Path

packages, lists, version = Path(sys.argv[1]), Path(sys.argv[2]), sys.argv[3]
identifiers = Path(sys.argv[4]).read_text().split()

def check(true, what):
    if not true:
        sys.exit(f"FAIL: {what}")

check(sorted(path.name for path in lists.iterdir()) == sorted(f"{one}.{version}.spdx.json" for one in identifiers), "not one list for each package")

def inside(identifier):
    result = json.loads((lists / f"{identifier}.{version}.spdx.json").read_text(encoding="utf-8"))
    nupkg = packages / f"{identifier}.{version}.nupkg"
    main = result["packages"][0]
    check(result["spdxVersion"] == "SPDX-2.3" and main["name"] == identifier and main["versionInfo"] == version, f"{identifier}: not the list of this package")
    check(main["checksums"][0]["checksumValue"] == hashlib.sha256(nupkg.read_bytes()).hexdigest(), f"{identifier}: the checksum is not that of the package")
    with zipfile.ZipFile(nupkg) as archive:
        held = {f"./{name}": archive.read(name) for name in archive.namelist()}
    listed = {one["fileName"]: {sum_["algorithm"]: sum_["checksumValue"] for sum_ in one["checksums"]} for one in result["files"]}
    check(sorted(listed) == sorted(held), f"{identifier}: the files listed are not the files in the package")
    for name, content in held.items():
        check(listed[name] == {"SHA1": hashlib.sha1(content).hexdigest(), "SHA256": hashlib.sha256(content).hexdigest()}, f"{identifier}: wrong checksum of {name}")
    code = hashlib.sha1("".join(sorted(hashlib.sha1(content).hexdigest() for content in held.values())).encode()).hexdigest()
    check(main["packageVerificationCode"]["packageVerificationCodeValue"] == code, f"{identifier}: wrong verification code")
    known = {"SPDXRef-DOCUMENT"} | {one["SPDXID"] for one in result["packages"] + result["files"]}
    for one in result["relationships"]:
        check(one["spdxElementId"] in known and one["relatedSpdxElement"] in known, f"{identifier}: a relationship names something that is not listed")
    used = {one.get("licenseDeclared", "") for one in result["packages"]}
    given = {one["licenseId"] for one in result.get("hasExtractedLicensingInfos", [])}
    check({one for one in used if one.startswith("LicenseRef-")} == given, f"{identifier}: a licence of its own has no text, or a text no use")
    return sorted(one["name"] for one in result["packages"][1:])

with zipfile.ZipFile(packages / f"NuxPdf.{version}.nupkg") as archive:
    reading = "## Data for reading the text of a PDF" in archive.read("THIRD-PARTY-NOTICES.md").decode("utf-8-sig")
data = ["Adobe Glyph List (agl-aglfn)", "Adobe's mapping resources for PDF (mapping-resources-pdf)"] if reading else []
check(inside("NuxPdf") == sorted(data + ["Glyph widths from Adobe's Core 14 AFM files", "NuxPdf.Fonts", "Tables made from Unicode data (UCD and CLDR)"]), "NuxPdf holds or asks for something else")
check(inside("NuxPdf.Fonts") == ["Arimo fonts", "Cousine fonts", "Tinos fonts"], "NuxPdf.Fonts holds something else")
check(inside("NuxPdf.Signing") == ["NuxPdf", "NuxPdf.Fonts", "System.Security.Cryptography.Pkcs"], "NuxPdf.Signing asks for something else")
check(len(inside("NuxPdf.Hyphenation")) == 12 + 2, "NuxPdf.Hyphenation does not list its 12 files of patterns and its two packages")
for language, script in (("Georgian", "Georgian"), ("Armenian", "Armenian"), ("Amharic", "Ethiopic")):
    check(inside(f"NuxPdf.Fonts.{language}") == [f"Noto Sans {script} fonts", "NuxPdf", "NuxPdf.Fonts"], f"NuxPdf.Fonts.{language} holds something else")
PYTHON

# What it must refuse: a package is missing, and a licence file whose owner it does not know.
refuses() {
  local said
  if said=$(python3 "$here/sbom.py" "$work/broken" "$work/refused" --created 2026-01-31T12:00:00Z 2>&1); then
    echo "FAIL: $1 was accepted" >&2
    exit 1
  fi
  case "$said" in *"$2"*) ;; *) echo "FAIL: $1 was refused for another reason: $said" >&2; exit 1 ;; esac
}
mkdir "$work/broken"
cp "$packages"/*.nupkg "$work/broken/"
rm "$work/broken/NuxPdf.Signing.$version.nupkg"
refuses "a release without NuxPdf.Signing" "expected one NuxPdf.Signing package"
cp "$packages/NuxPdf.Signing.$version.nupkg" "$work/broken/"
python3 -I - "$work/broken/NuxPdf.Fonts.$version.nupkg" <<'PYTHON'
import sys, zipfile
with zipfile.ZipFile(sys.argv[1], "a") as archive:
    archive.writestr("licenses/Unknown.txt", "somebody's")
PYTHON
refuses "a licence file of an unknown owner" "does not know what it belongs to"
cp "$packages/NuxPdf.Fonts.$version.nupkg" "$work/broken/"
python3 -I - "$work/broken/NuxPdf.$version.nupkg" <<'PYTHON'
import sys, zipfile
with zipfile.ZipFile(sys.argv[1]) as archive:
    held = [(info, archive.read(info)) for info in archive.infolist()]
with zipfile.ZipFile(sys.argv[1], "w") as archive:
    for info, content in held:
        archive.writestr(info, content + b"\n## Data of somebody new\n" if info.filename == "THIRD-PARTY-NOTICES.md" else content)
PYTHON
refuses "notices with a section of an unknown owner" "a section that tools/sbom.py does not know"

echo "The lists of what is inside the packages are right."
