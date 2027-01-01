#!/usr/bin/env bash
# Checks what the NuGet packages of a release declare and contain, so a packaging mistake fails the build.
#   tools/check-packages.sh <folder holding the packages> [--version <version>] [--commit <commit>] [--repository <folder>]
# The folder holds the packages that tools/packages.txt names, the symbols package of each, and nothing else.
# --version     the version all packages must have, for example 1.2.3 for the tag v1.2.3.
# --commit      the full hash of the commit the packages must have been built from by CI: each
#               package records it, and the source links in its symbols lead to the files of that
#               commit.
# --repository  the checked-out repository the packages were just built in. Then every assembly,
#               symbols file, documentation file, readme and licence text in the packages has to
#               be, byte for byte, the file the build made or the repository holds. So has every
#               page of the guide in the NuxPdf package, and the package has to hold whatever
#               lies in docs/guide of the repository.
# CI gives all three for every build. The release and publish workflows give the tag's version and
# commit: they have the packages only, and hold them against the files of the run that built them.
# tools/test-check-packages.sh tests this in CI.
#
# The checks are the program in tools/PackageCheck, which reads a package with the readers NuGet
# reads it with. A package may hold the files, elements and attributes written down there and
# nothing else. This script builds the program when it is first needed; that takes dotnet, which
# every job that runs this has, and fetches nothing.
#
# The documentation files in the packages NuxPdf, NuxPdf.Signing and NuxPdf.Hyphenation and in those with the fonts of a language have to describe what a program can use, all of it and
# nothing else: tools/PublicDescriptions writes it so in the build, and this looks at the result.
#
# This finds mistakes in how the packages were built, and files that were changed afterwards in
# the ways the test lists. It does not show who built them: everything it looks at without
# --repository can be written by hand. The publish workflow therefore takes the packages from the
# run of the release workflow, not from wherever they were put.
set -euo pipefail

here=$(cd "$(dirname "$0")" && pwd)
project="$here/PackageCheck"
program="$project/bin/check/PackageCheck.dll"
export DOTNET_NOLOGO=true DOTNET_CLI_TELEMETRY_OPTOUT=true

# Built on first use, and again when anything in tools/PackageCheck has changed since: a file
# that was edited or added, or a folder that gained or lost one. Only what the build itself
# writes there, bin and obj, is passed over. Looking costs next to nothing. Asking
# dotnet build every time, which would know as well, takes about a second, and the test runs
# this a hundred times.
changed() { find "$project" \( -path "$project/bin" -o -path "$project/obj" \) -prune -o -newer "$program" -print -quit; }
if [ ! -f "$program" ] || [ -n "$(changed)" ]; then
  log=$(mktemp)
  if ! dotnet build "$project/PackageCheck.csproj" --configuration Release --output "$project/bin/check" --verbosity quiet > "$log" 2>&1; then
    cat "$log" >&2
    rm -f "${log:?}"
    echo "FAIL: the package check itself, tools/PackageCheck, could not be built. No package was checked." >&2
    exit 2
  fi
  rm -f "${log:?}"
  touch "$program"
fi

exec dotnet "$program" "$@"
