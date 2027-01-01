#!/usr/bin/env python3
"""Writes, for each package of a release, the list of what is inside it (an SBOM, SPDX 2.3 as JSON).

    tools/sbom.py <folder with the packages> <folder to write to> --created <time>

The first folder holds the packages that tools/packages.txt names, all of one version. For each, the file
<id>.<version>.spdx.json is written: the package and every file in it with its checksum, the fonts, patterns and
tables of others that it holds, and the packages it asks for. <time> is what the list gives as the time it was made,
such as 2026-01-31T12:00:00Z: CI passes the time of the commit, so the same packages give the same files.

It needs Python and nothing beside it. tools/test-sbom.sh tests it in CI.
"""

import argparse
import hashlib
import io
import json
import re
import sys
import zipfile
from pathlib import Path
from xml.etree import ElementTree

REPOSITORY = "https://github.com/nuxtroncode/NuxPdf"
HERE = Path(__file__).resolve().parent

# The one package of others that a package here may ask for, and what its own description says of it.
OTHERS = {
    "System.Security.Cryptography.Pkcs": ("Organization: Microsoft", "MIT"),
}

# What NuxPdf.Hyphenation.dll holds, as THIRD-PARTY-NOTICES.md says it: the licence each file of patterns is
# distributed under. None is for the files with a short notice of their own, whose text goes into the list.
PATTERNS = {
    "hyph-da": "MIT", "hyph-de-1996": "MIT", "hyph-en-gb": "MIT", "hyph-en-us": None, "hyph-es": "MIT",
    "hyph-fr": "MIT", "hyph-it": "MIT", "hyph-nb": None, "hyph-nn": None, "hyph-no": None, "hyph-pl": "MIT",
    "hyph-pt": "BSD-3-Clause",
}

# The sections of THIRD-PARTY-NOTICES.md. A section that is not here stops the list, so that what a package comes to
# hold of somebody else is not left out of it without a word. The last three are of files that no package holds.
SECTIONS = {
    "Arimo, Tinos and Cousine fonts (shipped in NuxPdf.Fonts)", "Noto Sans fonts (each shipped in a package of its language)",
    "Hyphenation patterns (shipped in NuxPdf.Hyphenation)", "Adobe Core 14 font metrics", "Data for reading the text of a PDF",
    "Unicode Character Database", "DejaVu fonts (tests only)", "Latin Modern (tests only)", "Test PDFs",
}

# The data of others for reading the text of a PDF, which the section of that name describes.
READING = [
    ("Data-Adobe-Mapping-Resources", "Adobe's mapping resources for PDF (mapping-resources-pdf)", "20230118", "Copyright 1990-2023 Adobe. All rights reserved."),
    ("Data-Adobe-Glyph-List", "Adobe Glyph List (agl-aglfn)", "2.0", "Copyright 2002-2019 Adobe (http://www.adobe.com/)."),
]


def fail(message):
    print(f"FAIL: {message}", file=sys.stderr)
    sys.exit(1)


def digest(algorithm, content):
    return hashlib.new(algorithm, content).hexdigest()


def reference(text):
    """A name as SPDX takes it in an identifier: letters, digits, dots and hyphens."""
    return re.sub(r"[^A-Za-z0-9.-]", "-", text)


def read(path):
    """The files of a package by their names, and its description."""
    data = path.read_bytes()
    with zipfile.ZipFile(io.BytesIO(data)) as archive:
        entries = {name: archive.read(name) for name in archive.namelist()}
    described = [name for name in entries if name.endswith(".nuspec") and "/" not in name]
    if len(described) != 1:
        fail(f"{path.name} holds {len(described)} .nuspec files")
    metadata = ElementTree.fromstring(entries[described[0]])[0]
    fields = {child.tag.rsplit("}", 1)[-1]: child for child in metadata}
    return data, entries, fields


def component(identifier, name, licence, copyright_text, **more):
    """Something of others that is inside a package, not as a file of its own."""
    return {
        "SPDXID": f"SPDXRef-{reference(identifier)}",
        "name": name,
        "downloadLocation": "NOASSERTION",
        "filesAnalyzed": False,
        "licenseConcluded": "NOASSERTION",
        "licenseDeclared": licence,
        "copyrightText": copyright_text,
        **more,
    }


def embedded(package_id, entries):
    """What the assembly of a package holds that others made. The licence files in the package name it."""
    found, licences = [], []
    names = sorted(name[len("licenses/"):-len(".txt")] for name in entries if name.startswith("licenses/") and name.endswith(".txt"))
    for name in names:
        text = entries[f"licenses/{name}.txt"].decode("utf-8-sig")
        if name.startswith("OFL-"):
            family = re.sub(r"(?<=[a-z])(?=[A-Z])", " ", name[len("OFL-"):])
            found.append(component(f"Font-{name[len('OFL-'):]}", f"{family} fonts", "OFL-1.1", text.splitlines()[0].strip(), primaryPackagePurpose="FILE"))
        elif name in PATTERNS:
            licence = PATTERNS[name]
            if licence is None:
                licence = f"LicenseRef-{name}"
                licences.append({"licenseId": licence, "name": f"Notice of {name}", "extractedText": text})
            found.append(component(f"Patterns-{name}", f"{name} hyphenation patterns (tex-hyphen)", licence, "NOASSERTION",
                                   comment=f"The notice of its makers is in licenses/{name}.txt of the package."))
        else:
            fail(f"{package_id} has licenses/{name}.txt, and tools/sbom.py does not know what it belongs to")
    if package_id == "NuxPdf":
        adobe = "LicenseRef-Adobe-Core14-AFM"
        notices = entries["THIRD-PARTY-NOTICES.md"].decode("utf-8-sig")
        section = re.search(r"^## Adobe Core 14 font metrics\n(.*?)(?=^## )", notices, re.MULTILINE | re.DOTALL)
        if section is None or "## Unicode Character Database" not in notices:
            fail("THIRD-PARTY-NOTICES.md in NuxPdf no longer has the sections that tools/sbom.py reads")
        unknown = sorted(set(re.findall(r"^## (.+?)\s*$", notices, re.MULTILINE)) - SECTIONS)
        if unknown:
            fail(f"THIRD-PARTY-NOTICES.md has a section that tools/sbom.py does not know: {', '.join(unknown)}")
        if "## Data for reading the text of a PDF" in notices:
            found += [component(identifier, name, "BSD-3-Clause", copyright_text, versionInfo=release)
                      for identifier, name, release, copyright_text in READING]
        licences.append({"licenseId": adobe, "name": "Terms of Adobe's Core 14 AFM files", "extractedText": section[1].strip()})
        found.append(component("Data-Adobe-Core14-AFM", "Glyph widths from Adobe's Core 14 AFM files", adobe,
                               "Copyright (c) 1985, 1987, 1989, 1990, 1991, 1992, 1993, 1997 Adobe Systems Incorporated. All Rights Reserved."))
        found.append(component("Data-Unicode", "Tables made from Unicode data (UCD and CLDR)", "Unicode-3.0",
                               "Copyright (c) 1991-2026 Unicode, Inc.", comment="THIRD-PARTY-NOTICES.md in the package says which tables and which versions."))
    return found, licences


def document(package_id, version, packages, created):
    file = f"{package_id}.{version}.nupkg"
    data, entries, fields = packages[package_id]
    main = f"SPDXRef-{reference(package_id)}"
    licences, licence = [], fields.get("license")
    if licence is None:
        fail(f"{file} names no licence")
    if licence.get("type") == "expression":
        declared = licence.text
    else:
        declared = f"LicenseRef-{reference(package_id)}"
        licences.append({"licenseId": declared, "name": f"Licences of {package_id}", "extractedText": entries[licence.text].decode("utf-8-sig")})

    files, checksums = [], []
    for number, name in enumerate(sorted(entries)):
        sha1 = digest("sha1", entries[name])
        checksums.append(sha1)
        files.append({
            "SPDXID": f"SPDXRef-File-{number}",
            "fileName": f"./{name}",
            "checksums": [{"algorithm": "SHA1", "checksumValue": sha1}, {"algorithm": "SHA256", "checksumValue": digest("sha256", entries[name])}],
            "licenseConcluded": "NOASSERTION",
            "copyrightText": "NOASSERTION",
        })

    def described(identifier, data, fields):
        return {
            "name": identifier,
            "versionInfo": version,
            "supplier": f"Organization: {fields['authors'].text}",
            "packageFileName": f"{identifier}.{version}.nupkg",
            "downloadLocation": f"{REPOSITORY}/releases/download/v{version}/{identifier}.{version}.nupkg",
            "checksums": [{"algorithm": "SHA256", "checksumValue": digest("sha256", data)}],
            "externalRefs": [{"referenceCategory": "PACKAGE-MANAGER", "referenceType": "purl", "referenceLocator": f"pkg:nuget/{identifier}@{version}"}],
        }

    listed = [{
        "SPDXID": main,
        **described(package_id, data, fields),
        "filesAnalyzed": True,
        # SPDX 2.3, 7.9: the SHA1 of the SHA1 of every file, sorted and written one after the other.
        "packageVerificationCode": {"packageVerificationCodeValue": digest("sha1", "".join(sorted(checksums)).encode())},
        "licenseConcluded": "NOASSERTION",
        "licenseDeclared": declared,
        "copyrightText": fields["copyright"].text,
        "comment": "The checksum is that of the file on the GitHub release. nuget.org adds its signature to the file it serves, which gives that one another checksum.",
    }]
    relationships = [{"spdxElementId": "SPDXRef-DOCUMENT", "relationshipType": "DESCRIBES", "relatedSpdxElement": main}]
    relationships += [{"spdxElementId": main, "relationshipType": "CONTAINS", "relatedSpdxElement": one["SPDXID"]} for one in files]

    inside, more = embedded(package_id, entries)
    listed += inside
    licences += more
    relationships += [{"spdxElementId": main, "relationshipType": "CONTAINS", "relatedSpdxElement": one["SPDXID"]} for one in inside]

    # What the package asks for, directly or through a package of this release.
    wanted, seen = [package_id], {package_id}
    while wanted:
        asking = wanted.pop(0)
        dependencies = packages[asking][2]["dependencies"]
        versions = {one.get("id"): one.get("version") for one in dependencies.iter() if one.tag.endswith("}dependency")}
        for needed, asked in sorted(versions.items()):
            identifier = f"SPDXRef-{reference(needed)}"
            relationships.append({"spdxElementId": f"SPDXRef-{reference(asking)}", "relationshipType": "DEPENDS_ON", "relatedSpdxElement": identifier})
            if needed in seen:
                continue
            seen.add(needed)
            if needed in packages:
                if asked != f"[{version}]":
                    fail(f"{asking} asks for {needed} '{asked}', not for exactly [{version}]")
                wanted.append(needed)
                listed.append({"SPDXID": identifier, **described(needed, packages[needed][0], packages[needed][2]), "filesAnalyzed": False,
                               "licenseConcluded": "NOASSERTION", "licenseDeclared": packages[needed][2]["license"].text,
                               "copyrightText": packages[needed][2]["copyright"].text})
            elif needed in OTHERS:
                supplier, licence_of_it = OTHERS[needed]
                listed.append(component(needed, needed, licence_of_it, "NOASSERTION", versionInfo=asked, supplier=supplier,
                                        externalRefs=[{"referenceCategory": "PACKAGE-MANAGER", "referenceType": "purl", "referenceLocator": f"pkg:nuget/{needed}@{asked}"}],
                                        comment="The lowest version the package asks for. A project may get a later one."))
            else:
                fail(f"{asking} asks for {needed}, which tools/sbom.py does not know")

    result = {
        "spdxVersion": "SPDX-2.3",
        "dataLicense": "CC0-1.0",
        "SPDXID": "SPDXRef-DOCUMENT",
        "name": f"{package_id}-{version}",
        "documentNamespace": f"{REPOSITORY}/spdx/{package_id}-{version}-{digest('sha256', data)}",
        "creationInfo": {"created": created, "creators": ["Organization: Nuxtron", "Tool: NuxPdf-tools-sbom.py"]},
        "comment": "Made from the package itself. .NET, which a program needs to run, is not listed.",
        "packages": listed,
        "files": files,
        "relationships": relationships,
    }
    if licences:
        result["hasExtractedLicensingInfos"] = licences
    return result


def main():
    arguments = argparse.ArgumentParser(description="Writes the SBOM of each package of a release.")
    arguments.add_argument("packages", type=Path)
    arguments.add_argument("out", type=Path)
    arguments.add_argument("--created", required=True)
    given = arguments.parse_args()
    if not re.fullmatch(r"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ", given.created):
        fail(f"--created takes a time such as 2026-01-31T12:00:00Z, not '{given.created}'")

    identifiers = (HERE / "packages.txt").read_text().split()
    packages, versions = {}, set()
    for identifier in identifiers:
        found = [path for path in given.packages.glob("*.nupkg") if re.fullmatch(re.escape(identifier) + r"\.\d.*\.nupkg", path.name)]
        if len(found) != 1:
            fail(f"expected one {identifier} package in {given.packages}, found {len(found)}")
        packages[identifier] = read(found[0])
        versions.add(packages[identifier][2]["version"].text)
    if len(versions) != 1:
        fail(f"the packages have different versions: {', '.join(sorted(versions))}")
    version = versions.pop()

    given.out.mkdir(parents=True, exist_ok=True)
    for identifier in identifiers:
        path = given.out / f"{identifier}.{version}.spdx.json"
        path.write_text(json.dumps(document(identifier, version, packages, given.created), indent=2) + "\n", encoding="utf-8", newline="\n")
        print(path.name)


if __name__ == "__main__":
    main()
