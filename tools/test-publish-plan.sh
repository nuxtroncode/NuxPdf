#!/usr/bin/env bash
# Tests tools/publish-plan.sh without nuget.org: a stand-in for curl answers from files this test
# writes, so each case is an answer nuget.org could give.
#   tools/test-publish-plan.sh
# CI runs it. It needs bash, and perl with JSON::PP, which perl brings.
set -uo pipefail

here=$(cd "$(dirname "$0")" && pwd)
work=$(mktemp -d)
trap 'rm -rf "${work:?}"' EXIT
failed=0
cases=0
problem() { echo "FAIL: $*" >&2; failed=1; }

# The stand-in: it takes the options publish-plan.sh gives curl, looks the address up among the
# files of the case, writes the body where --output says and prints the status. An address the
# case has no answer for is a host that cannot be reached.
mkdir "$work/bin"
cat > "$work/bin/curl" <<'CURL'
#!/usr/bin/env bash
output=
address=
while [ $# -gt 0 ]; do
  case "$1" in
    --output) output=$2; shift 2 ;;
    --write-out | --retry | --max-time) shift 2 ;;
    --*) shift ;;
    *) address=$1; shift ;;
  esac
done
echo "$address" >> "$FAKE_NUGET/asked"
name=$(printf '%s' "$address" | tr -c 'A-Za-z0-9.-' '_')
if [ ! -f "$FAKE_NUGET/$name.status" ]; then
  echo "curl: (6) Could not resolve host" >&2
  exit 6
fi
if [ -f "$FAKE_NUGET/$name.body" ]; then cp "$FAKE_NUGET/$name.body" "$output"; else : > "$output"; fi
cat "$FAKE_NUGET/$name.status"
CURL
chmod +x "$work/bin/curl"

services='{"version":"3.0.0","resources":[
  {"@id":"https://example.invalid/query","@type":"SearchQueryService"},
  {"@id":"https://packages.example.invalid/flat/","@type":"PackageBaseAddress/3.0.0","comment":"Base URL"}]}'

# answer <address> <status> [<body>]: what the stand-in says at an address, in the case being set up.
answer() {
  local name
  name=$(printf '%s' "$1" | tr -c 'A-Za-z0-9.-' '_')
  printf '%s' "$2" > "$work/nuget/$name.status"
  if [ $# -ge 3 ]; then printf '%s' "$3" > "$work/nuget/$name.body"; fi
}
# A new case: nuget.org with its list of services and no packages.
nuget() {
  rm -rf "${work:?}/nuget"
  mkdir "$work/nuget"
  answer https://api.nuget.org/v3/index.json 200 "$services"
}
# has <package id in lowercase> <versions as JSON strings>: nuget.org has these versions of a package.
has() { answer "https://packages.example.invalid/flat/$1/index.json" 200 "{\"versions\":[$2]}"; }
# none <package id in lowercase>: nuget.org has no package of this name.
none() { answer "https://packages.example.invalid/flat/$1/index.json" 404; }

# plan <what is tested> <exit code> <lines expected on standard output> <version> <id>...
plan() {
  local what=$1 expected_status=$2 expected=$3 status=0 actual
  shift 3
  cases=$((cases + 1))
  actual=$(PATH="$work/bin:$PATH" FAKE_NUGET="$work/nuget" bash "$here/publish-plan.sh" "$@" 2> "$work/errors") || status=$?
  [ "$status" -eq "$expected_status" ] || problem "$what: exit code $status, expected $expected_status. It said: $(cat "$work/errors")"
  [ "$actual" = "$expected" ] || problem "$what: the plan is '$actual', expected '$expected'"
}
says() { grep -q -F -- "$1" "$work/errors" || problem "the last case did not say: $1. It said: $(cat "$work/errors")"; }

nuget; none nuxpdf.fonts; none nuxpdf
plan "neither package is on nuget.org" 0 "push NuxPdf.Fonts
push NuxPdf" 1.2.3 NuxPdf.Fonts NuxPdf
says "nuget.org does not have NuxPdf.Fonts 1.2.3: it is to be pushed."
# The package's name is asked in lowercase, as nuget.org wants it, at the address its list of services gives.
grep -q -x -F "https://packages.example.invalid/flat/nuxpdf.fonts/index.json" "$work/nuget/asked" \
  || problem "the versions of NuxPdf.Fonts were not asked at the address the list of services gives: $(cat "$work/nuget/asked")"

nuget; has nuxpdf.fonts '"1.2.2","1.2.3"'; has nuxpdf '"1.2.2"'
plan "a publish that stopped after the first package" 0 "there NuxPdf.Fonts
push NuxPdf" 1.2.3 NuxPdf.Fonts NuxPdf
says "nuget.org has NuxPdf.Fonts 1.2.3 already."
says "nuget.org does not have NuxPdf 1.2.3: it is to be pushed."

nuget; has nuxpdf.fonts '"1.2.3"'; none nuxpdf
plan "the first package is there and the second has never been published" 0 "there NuxPdf.Fonts
push NuxPdf" 1.2.3 NuxPdf.Fonts NuxPdf

nuget; none nuxpdf.fonts; has nuxpdf '"1.2.3"'
plan "only the second package is there" 0 "push NuxPdf.Fonts
there NuxPdf" 1.2.3 NuxPdf.Fonts NuxPdf

nuget; has nuxpdf.fonts '"1.2.2","1.2.3"'; has nuxpdf '"1.2.3","1.3.0"'
plan "both packages are there" 1 "there NuxPdf.Fonts
there NuxPdf" 1.2.3 NuxPdf.Fonts NuxPdf
says "Version 1.2.3 is on nuget.org in full. There is nothing to publish"

# Three packages, and then all seven, in the order the publish workflow gives them.
nuget; has nuxpdf.fonts '"1.2.3"'; has nuxpdf '"1.2.3"'; none nuxpdf.signing
plan "two of three are there and the third has never been published" 0 "there NuxPdf.Fonts
there NuxPdf
push NuxPdf.Signing" 1.2.3 NuxPdf.Fonts NuxPdf NuxPdf.Signing

nuget; has nuxpdf.fonts '"1.2.3"'; has nuxpdf '"1.2.3"'; has nuxpdf.signing '"1.2.3"'; has nuxpdf.hyphenation '"1.2.3"'; has nuxpdf.fonts.georgian '"1.2.3"'; none nuxpdf.fonts.armenian; none nuxpdf.fonts.amharic
plan "the last two have never been published" 0 "there NuxPdf.Fonts
there NuxPdf
there NuxPdf.Signing
there NuxPdf.Hyphenation
there NuxPdf.Fonts.Georgian
push NuxPdf.Fonts.Armenian
push NuxPdf.Fonts.Amharic" 1.2.3 $(cat "$here/packages.txt")

# The publish workflow has a step for each package. Its names and their order are those of the list.
cases=$((cases + 1))
pushed=$(sed -n 's|^ *dotnet nuget push "packages/\(.*\)\.\$VERSION\.nupkg".*|\1|p' "$here/../.github/workflows/publish.yml")
[ "$pushed" = "$(cat "$here/packages.txt")" ] || problem "the publish workflow pushes other packages than tools/packages.txt names, or in another order: $pushed"

# nuget.org takes versions that differ in case only for one version, and lists them in lowercase.
nuget; has nuxpdf.fonts '"1.2.3-preview.4"'; has nuxpdf '"1.2.3-preview.4"'
plan "the version is there, written in another case" 1 "there NuxPdf.Fonts
there NuxPdf" 1.2.3-PREVIEW.4 NuxPdf.Fonts NuxPdf

nuget; has nuxpdf.fonts '"1.2.3","1.2.3-preview.40","11.2.3-preview.4","1.2.3-preview.4.1"'; has nuxpdf '"1.2.3-preview"'
plan "versions that only look like the one asked for" 0 "push NuxPdf.Fonts
push NuxPdf" 1.2.3-preview.4 NuxPdf.Fonts NuxPdf

# When nuget.org cannot be asked, there is no plan: nothing is pushed on a guess.
nuget; rm "${work:?}/nuget/https___api.nuget.org_v3_index.json.status"
plan "nuget.org cannot be reached" 2 "" 1.2.3 NuxPdf.Fonts NuxPdf
says "nuget.org could not be reached at https://api.nuget.org/v3/index.json."

nuget; has nuxpdf.fonts '"1.2.3"'
plan "the second package cannot be asked" 2 "" 1.2.3 NuxPdf.Fonts NuxPdf
says "nuget.org could not be reached at https://packages.example.invalid/flat/nuxpdf/index.json."

nuget; none nuxpdf.fonts; answer https://packages.example.invalid/flat/nuxpdf/index.json 503 "busy"
plan "nuget.org answers with an error" 2 "" 1.2.3 NuxPdf.Fonts NuxPdf
says "nuget.org answered 503 at https://packages.example.invalid/flat/nuxpdf/index.json."

nuget; answer https://packages.example.invalid/flat/nuxpdf.fonts/index.json 200 "<html>Sign in</html>"; none nuxpdf
plan "an answer that is not a list of versions" 2 "" 1.2.3 NuxPdf.Fonts NuxPdf
says "is not a list of versions"

nuget; answer https://packages.example.invalid/flat/nuxpdf.fonts/index.json 200 '{"versions":"1.2.3"}'; none nuxpdf
plan "an answer whose versions are not a list" 2 "" 1.2.3 NuxPdf.Fonts NuxPdf

nuget; answer https://api.nuget.org/v3/index.json 200 '{"version":"3.0.0","resources":[{"@id":"https://example.invalid/query","@type":"SearchQueryService"}]}'
plan "a list of services without the one that lists versions" 2 "" 1.2.3 NuxPdf.Fonts NuxPdf
says "does not name the service that lists a package's versions"

nuget; answer https://api.nuget.org/v3/index.json 200 '{"resources":[{"@id":"http://packages.example.invalid/flat/","@type":"PackageBaseAddress/3.0.0"}]}'
plan "a service that is not at an https address" 2 "" 1.2.3 NuxPdf.Fonts NuxPdf
says "which is not an https address"

nuget; answer https://api.nuget.org/v3/index.json 500
plan "the list of services answers with an error" 2 "" 1.2.3 NuxPdf.Fonts NuxPdf

# The address of the service with no slash at its end, and its type given as a list.
nuget; answer https://api.nuget.org/v3/index.json 200 '{"resources":[{"@id":"https://packages.example.invalid/flat","@type":["Other","PackageBaseAddress/3.0.0"]}]}'
has nuxpdf.fonts '"1.2.3"'; none nuxpdf
plan "the service's address without a slash at its end" 0 "there NuxPdf.Fonts
push NuxPdf" 1.2.3 NuxPdf.Fonts NuxPdf

cases=$((cases + 1))
if PATH="$work/bin:$PATH" FAKE_NUGET="$work/nuget" bash "$here/publish-plan.sh" 1.2.3 > /dev/null 2>&1; then
  problem "a plan for no package at all was made"
fi

if [ "$failed" -ne 0 ]; then exit 1; fi
echo "publish-plan.sh OK: $cases cases."
