#!/usr/bin/env bash
# Tests tools/test-installed-package.sh: it has to accept the packages CI has just packed, and refuse
# packages that are each the real one with one change, each for the reason that is the change.
#   tools/test-test-installed-package.sh <folder holding the packages> <their version> <the repository they were built in>
# CI runs it after packing, on Linux. Each case installs a package into a new project and builds and
# runs the programs of the guide, as the script does, so the whole takes some minutes. It needs perl
# with the modules perl brings for zip files, as tools/test-check-packages.sh does; where they are
# missing, the test fails and says so.
set -uo pipefail

here=$(cd "$(dirname "$0")" && pwd)
usage="usage: test-test-installed-package.sh <folder> <version> <repository>"
good=$(cd "${1:?$usage}" && pwd)
version=${2:?$usage}
repository=$(cd "${3:?$usage}" && pwd)

work=$(mktemp -d)
trap 'rm -rf "${work:?}"' EXIT
failed=0
cases=0
problem() { echo "FAIL: $*" >&2; failed=1; }

if ! perl -MIO::Uncompress::Unzip -MIO::Compress::Zip -e 1 2> /dev/null; then
  echo "FAIL: this test needs perl with IO::Uncompress::Unzip and IO::Compress::Zip, to change the packages it tests with. No case was run." >&2
  exit 1
fi

core="NuxPdf.$version.nupkg"
framework=net10.0 # of the project the packages are installed into
run() { bash "$here/test-installed-package.sh" "$@" "$framework" > "$work/output" 2> "$work/errors"; }

# accepted <what is tested> <folder>
accepted() {
  cases=$((cases + 1))
  run "$2" "$version" "$repository" || problem "$1: refused. It said: $(tail -n 20 "$work/errors")"
}

# refused <what is tested> <folder> <version> <words the reason must contain>...
refused() {
  local what=$1 folder=$2 asked=$3; shift 3
  cases=$((cases + 1))
  if run "$folder" "$asked" "$repository"; then problem "$what: accepted"; return; fi
  for reason in "$@"; do
    grep "^FAIL: " "$work/errors" | grep -q -F -- "$reason" \
      || problem "$what: refused, but not because '$reason'. It said: $(grep '^FAIL: ' "$work/errors" | head -n 5)"
  done
}

# A fresh copy of the good packages, to break in one way. Prints its folder.
copy() {
  rm -rf "${work:?}/copy"
  mkdir "$work/copy"
  cp "$good"/*.nupkg "$work/copy/"
  echo "$work/copy"
}

change() {
  perl "$here/change-package.pl" "$@" 2> "$work/change-errors" \
    || problem "the test could not change $(basename "$1") ($2 $3): $(cat "$work/change-errors")"
}

# rewrite <folder> <file in the NuxPdf package> <perl substitution>: changes the bytes of one file
# once. perl keeps them as they are; under Git Bash, sed drops the \r of a line end.
rewrite() {
  unzip -p "$1/$core" "$2" > "$work/before"
  perl -0777 -e 'binmode STDIN; binmode STDOUT; $_ = <STDIN>; '"$3"'; print' < "$work/before" > "$work/after"
  cmp -s "$work/before" "$work/after" && problem "the test could not change $2 with $3"
  change "$1/$core" replace "$2" "$work/after"
}

accepted "the packages as packed" "$good"

# Writing a package again without changing it must not be what makes the cases below fail.
broken=$(copy)
unzip -p "$broken/$core" NuxPdf.nuspec > "$work/same"
change "$broken/$core" replace NuxPdf.nuspec "$work/same"
accepted "the packages written again by the test, unchanged" "$broken"

refused "a version that no package in the folder has" "$good" 9.9.9 "could not be installed into a new project"

# A content file the package does not declare: NuGet hands it to the project to compile, and the
# build fails. The check that is meant for it says so before the build does.
echo "# Notes" > "$work/notes.md"
broken=$(copy)
change "$broken/$core" add contentFiles/any/any/notes.md "$work/notes.md"
refused "a content file that the package does not declare" "$broken" "$version" \
  "the package adds a content file or a build file to every project that installs it" "contentFiles" "notes.md"
first=$(grep -m 1 "^FAIL: " "$work/errors")
case $first in
  "FAIL: the package adds a content file"*) ;;
  *) problem "a content file that the package does not declare: the first failure it names is not the content file, but: $first" ;;
esac

echo '<Project />' > "$work/build.targets"
broken=$(copy)
change "$broken/$core" add build/NuxPdf.targets "$work/build.targets"
refused "a build file that NuGet imports into the project" "$broken" "$version" \
  "the package adds a content file or a build file to every project that installs it" "<Import"

broken=$(copy)
change "$broken/$core" remove docs/guide/tables.md
refused "the guide without one of its pages" "$broken" "$version" "docs/guide of the installed package does not hold the files of the repository's docs/guide"

unzip -p "$good/$core" docs/guide/tables.md > "$work/page"
broken=$(copy)
change "$broken/$core" add docs/guide/more.md "$work/page"
refused "the guide with a page the repository does not have" "$broken" "$version" "docs/guide of the installed package does not hold the files of the repository's docs/guide"

broken=$(copy)
rewrite "$broken" docs/guide/tables.md 's/NuxPdf/NuxPdg/'
refused "a page with one letter changed" "$broken" "$version" "docs/guide/tables.md of the installed package is not the repository's file"

broken=$(copy)
change "$broken/$core" remove AGENTS.md
refused "a package without AGENTS.md" "$broken" "$version" "AGENTS.md at the root of the installed package is not the repository's"

broken=$(copy)
change "$broken/$core" remove skills/nuxpdf/SKILL.md
refused "a package without the skill" "$broken" "$version" "skills/nuxpdf/SKILL.md of the installed package is not the repository's"

# Without its build for .NET 11, the package still installs into a project for .NET 11, which then takes the other build.
broken=$(copy)
change "$broken/$core" remove lib/net11.0/NuxPdf.dll
change "$broken/$core" remove lib/net11.0/NuxPdf.xml
framework=net11.0
refused "a package without the build for .NET 11" "$broken" "$version" "a project for net11.0 does not take lib/net11.0/NuxPdf.dll of the package. It took: \"lib/net10.0/NuxPdf.dll\""
framework=net10.0

echo '<?xml version="1.0"?><doc><members /></doc>' > "$work/comments.xml"
broken=$(copy)
change "$broken/$core" replace lib/net10.0/NuxPdf.xml "$work/comments.xml"
refused "a package without the documentation comments" "$broken" "$version" "does not hold the documentation comments"

broken=$(copy)
rewrite "$broken" NuxPdf.nuspec 's|<dependency id="NuxPdf.Fonts"[^>]*/>||'
refused "a package that does not bring the fonts" "$broken" "$version" "installing NuxPdf did not install NuxPdf.Fonts $version with it"

broken=$(copy)
rewrite "$broken" docs/guide/ai-assistants.md 's/doc\.Save\("report\.pdf"\);/doc.Save("report.pdf")/'
refused "a program of the page that does not build" "$broken" "$version" "program 1 of the page does not build when it is pasted into Program.cs"

broken=$(copy)
rewrite "$broken" docs/guide/ai-assistants.md 's/PdfImage\.FromFile\("logo\.png"\);/PdfImage.FromFile("missing.png");/'
refused "a program of the page that builds and then fails" "$broken" "$version" "program 5 of the page builds and then fails"

broken=$(copy)
rewrite "$broken" docs/guide/ai-assistants.md 's/```csharp sample=MailingLabels/```csharp/'
refused "the page with one program fewer" "$broken" "$version" "the page of the installed package shows 4 programs, expected 5"

if [ "$failed" -ne 0 ]; then exit 1; fi
echo "test-installed-package.sh OK: $cases cases."
