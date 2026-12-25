#!/usr/bin/env bash
# Tests tools/release-version.sh, the rule that turns a release tag into a package version.
#   tools/test-release-version.sh
# CI runs it. It needs nothing but bash.
set -uo pipefail

here=$(cd "$(dirname "$0")" && pwd)
errors=$(mktemp)
trap 'rm -f "$errors"' EXIT
failed=0
problem() { echo "FAIL: $*" >&2; failed=1; }

# A tag that is a version: the version comes out, and nothing is said.
gives() {
  local tag=$1 expected=$2 actual status=0
  actual=$(bash "$here/release-version.sh" "$tag" 2> "$errors") || status=$?
  [ "$status" -eq 0 ] || { problem "'$tag' was refused: $(cat "$errors")"; return; }
  [ "$actual" = "$expected" ] || problem "'$tag' gave '$actual', expected '$expected'"
  [ ! -s "$errors" ] || problem "'$tag' was accepted with a message: $(cat "$errors")"
}

# A tag that is not: no version comes out, the exit code is 1, and one line says what a tag looks like.
refused() {
  local tag=$1 actual status=0
  actual=$(bash "$here/release-version.sh" "$tag" 2> "$errors") || status=$?
  [ "$status" -eq 1 ] || problem "'$tag' ended with exit code $status, expected 1"
  [ -z "$actual" ] || problem "'$tag' was refused but printed '$actual'"
  [ "$(wc -l < "$errors")" -eq 1 ] || problem "'$tag' was refused with $(wc -l < "$errors") lines, expected 1"
  grep -q -F "is not a release tag" "$errors" || problem "the message for '$tag' does not say it is not a release tag"
  grep -q -F "v1.2.3 and v1.2.3-preview.4" "$errors" || problem "the message for '$tag' gives no examples of a release tag"
}

gives v1.2.3 1.2.3
gives v1.2.3-preview.4 1.2.3-preview.4
gives v0.1.0-preview.1 0.1.0-preview.1
gives v0.0.1 0.0.1
gives v10.20.30 10.20.30
gives v1.0.0-rc.1 1.0.0-rc.1
gives v1.0.0-alpha 1.0.0-alpha
gives v1.0.0-0 1.0.0-0
gives v1.0.0-0a.b-c.10 1.0.0-0a.b-c.10
gives v0.0.1-test.1 0.0.1-test.1
gives v1.0.0-rc-1 1.0.0-rc-1
gives v65534.65534.65534 65534.65534.65534
# A version of exactly 64 characters, the longest nuget.org takes.
gives v1.2.3-aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa 1.2.3-aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa

refused ""
refused v
refused 1.2.3
refused V1.2.3
refused vnext
refused v1
refused v1.2
refused v1.2.3.4
refused v1.2.x
refused v01.2.3
refused v1.02.3
refused v1.2.03
refused v1.2.3-
refused v1.2.3-preview.
refused v1.2.3-preview..4
refused v1.2.3-preview.04
refused v1.2.3-pre_view
refused v1.2.3+build.5
refused v1.2.3-preview.4+build.5
refused "v1.2.3 "
refused " v1.2.3"
refused "v1.2.3 -p:Other=1"
refused "v1.2.3
v1.2.4"
refused release-1.2.3
refused v1.2.3/extra
refused v0.0.0-dev
refused v0.0.0-DEV

# 0.0.0-dev, the version of a build that is not a release, is below every release: no tag gives 0.0.0.
refused v0.0.0
refused v0.0.0-alpha
refused v0.0.0-0
refused v0.0.0-test.1
refused v0.0.0-dev.1
refused v0.0.0-zzz

# One spelling for one version: NuGet does not tell uppercase from lowercase.
refused v1.0.0-PREVIEW.1
refused v1.0.0-Preview.1
refused v1.0.0-rc.A
refused v1.0.0-0A

# The numbers have to fit into an assembly version, and the whole into what nuget.org takes.
refused v1.70000.0
refused v65535.0.0
refused v0.65535.0
refused v1.2.65535
refused v99999999999999999999.0.0
refused v1.2.3-aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa

# The message names the tag it refused, so the person who pushed it sees which one it was.
bash "$here/release-version.sh" vnext 2> "$errors" > /dev/null
grep -q -F "'vnext'" "$errors" || problem "the message does not name the tag that was refused"

# A tag that is refused for a reason of its own is told that reason.
reason() {
  local tag=$1 words=$2
  bash "$here/release-version.sh" "$tag" 2> "$errors" > /dev/null
  grep -q -F -- "$words" "$errors" || problem "the message for '$tag' does not say: $words. It says: $(cat "$errors")"
}
reason v1.0.0-PREVIEW.1 "written in lowercase, because NuGet takes 1.0.0-preview.1 and 1.0.0-PREVIEW.1 for one version"
reason v1.70000.0 "No number of a version is above 65534"
reason v1.2.3-aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa "at most 64 characters, and this one has 65"
reason v0.0.0-alpha "A release is above 0.0.0"
reason v0.0.0-dev "A release is above 0.0.0"

# A build that is not a release has the version no tag can ask for.
props="$here/../src/Directory.Build.props"
grep -q -F "<Version Condition=\"'\$(Version)' == ''\">0.0.0-dev</Version>" "$props" \
  || problem "src/Directory.Build.props no longer gives a build without a tag the version 0.0.0-dev"

if [ "$failed" -ne 0 ]; then exit 1; fi
echo "release-version.sh OK."
