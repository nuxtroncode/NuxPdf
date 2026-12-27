#!/usr/bin/env bash
# Shows what CONTRIBUTING.md says of a machine that has the .NET 10 SDK and no later one: the library and its tests
# build, for .NET 10 alone, and packing NuxPdf stops with a message instead of making a package without its build for
# .NET 11.
#   tools/test-sdk-10.sh <the repository>
# It works in a copy of the last commit, and asks there for the SDK of .NET 10, which has to be installed. CI runs it.
set -uo pipefail

repository=$(cd "${1:?usage: test-sdk-10.sh <repository>}" && pwd)
export DOTNET_NOLOGO=true DOTNET_CLI_TELEMETRY_OPTOUT=true
work=$(mktemp -d)
trap 'cd /; rm -rf "${work:?}"' EXIT
fail() { cat "$work/log" >&2; echo "FAIL: $*" >&2; exit 1; }

mkdir "$work/copy"
git -C "$repository" archive HEAD | tar -x -C "$work/copy" || exit 1
cd "$work/copy" || exit 1
sed -i 's/"latestMajor"/"latestMinor"/' global.json
sdk=$(dotnet --version 2> "$work/log")
case $sdk in
  10.*) ;;
  *) fail "this needs the .NET 10 SDK, and dotnet gave '$sdk'" ;;
esac

dotnet build tests/NuxPdf.Tests -c Release -nodeReuse:false -p:UseSharedCompilation=false > "$work/log" 2>&1 \
  || fail "the tests do not build with the SDK $sdk"
built=$(ls src/NuxPdf/bin/Release)
[ "$built" = net10.0 ] || fail "the SDK $sdk was expected to build NuxPdf for net10.0 alone, and built: $built"

if dotnet pack src/NuxPdf -c Release --no-build -o "$work/packages" > "$work/log" 2>&1; then
  fail "the SDK $sdk packed NuxPdf, which it cannot build for .NET 11"
fi
grep -q "error NUXPDFPACK: .*install the .NET 11 SDK" "$work/log" || fail "packing with the SDK $sdk failed, but not with the message that says why"
[ ! -e "$work/packages" ] || fail "packing with the SDK $sdk left something behind: $(ls "$work/packages")"
echo "The .NET 10 SDK alone OK: $sdk builds NuxPdf and its tests for .NET 10, and says why it does not pack."
