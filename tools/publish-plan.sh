#!/usr/bin/env bash
# Says which packages of a version still have to be pushed to nuget.org, by asking nuget.org
# which of them it has already. A publish that stopped half-way can then be started again and
# pushes only what is missing, and a publish of a version that is there in full is refused.
#   tools/publish-plan.sh <version> <package id>...
# Prints one line for each id, in the order given:
#   push <id>    nuget.org does not have this version of the package
#   there <id>   nuget.org has it already
# and says the same in words on standard error. The exit code is
#   0  at least one package is still to be pushed
#   1  nuget.org has every one of them already: there is nothing to publish
#   2  nuget.org could not be asked, or its answer could not be read; nothing is printed
# It asks the list of versions nuget.org keeps for each package, which needs no key and includes
# unlisted versions. nuget.org lists a version some minutes after it was pushed, not at once.
# The publish workflow runs this before it signs in. tools/test-publish-plan.sh tests it in CI.
# It needs curl, and perl with JSON::PP, which perl brings.
set -euo pipefail
export LC_ALL=C

usage="usage: publish-plan.sh <version> <package id>..."
version=${1:?$usage}
shift
[ $# -gt 0 ] || { echo "$usage" >&2; exit 2; }

# Where a NuGet client starts: the list of the services of nuget.org.
service_index=https://api.nuget.org/v3/index.json

work=$(mktemp -d)
trap 'rm -rf "${work:?}"' EXIT
stop() { echo "$*" >&2; exit 2; }

# get <address> <file>: fetches into the file and prints the HTTP status.
get() {
  curl --silent --show-error --location --retry 3 --max-time 60 --output "$2" --write-out '%{http_code}' "$1" \
    || stop "nuget.org could not be reached at $1."
}

status=$(get "$service_index" "$work/services")
[ "$status" = 200 ] || stop "nuget.org answered $status at $service_index."
# The address under which nuget.org keeps, for each package, the list of its versions.
base=$(perl -MJSON::PP -e '
  my $index = decode_json(do { local $/; <STDIN> });
  for my $resource (@{ $index->{resources} }) {
    my $type = $resource->{"\@type"};
    for my $name (ref $type ? @$type : $type) {
      if ($name eq "PackageBaseAddress/3.0.0") { print $resource->{"\@id"}; exit 0 }
    }
  }
  exit 1' < "$work/services" 2> /dev/null) \
  || stop "The answer at $service_index does not name the service that lists a package's versions (PackageBaseAddress/3.0.0)."
[[ $base == https://* ]] || stop "The service that lists a package's versions is at '$base', which is not an https address."

plan=()
to_push=0
for id in "$@"; do
  address="${base%/}/${id,,}/index.json"
  status=$(get "$address" "$work/versions")
  case "$status" in
    404)
      # nuget.org has no version of a package with this name.
      found=no ;;
    200)
      result=0
      perl -MJSON::PP -e '
        my $wanted = lc shift;
        my $answer = decode_json(do { local $/; <STDIN> });
        ref $answer eq "HASH" && ref $answer->{versions} eq "ARRAY" or exit 2;
        exit((grep { lc $_ eq $wanted } @{ $answer->{versions} }) ? 0 : 1)' "$version" < "$work/versions" 2> /dev/null || result=$?
      case "$result" in
        0) found=yes ;;
        1) found=no ;;
        *) stop "The answer at $address is not a list of versions." ;;
      esac ;;
    *) stop "nuget.org answered $status at $address." ;;
  esac
  if [ "$found" = yes ]; then
    plan+=("there $id")
  else
    plan+=("push $id")
    to_push=$((to_push + 1))
  fi
done

for line in "${plan[@]}"; do
  echo "$line"
  case "$line" in
    "there "*) echo "nuget.org has ${line#there } $version already." >&2 ;;
    *) echo "nuget.org does not have ${line#push } $version: it is to be pushed." >&2 ;;
  esac
done
if [ "$to_push" -eq 0 ]; then
  echo "Version $version is on nuget.org in full. There is nothing to publish, and a version there is never replaced." >&2
  exit 1
fi
