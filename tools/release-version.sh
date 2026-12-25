#!/usr/bin/env bash
# Turns the git tag of a release into the version of its packages. The rule is here and nowhere else:
#   v1.2.3            gives 1.2.3
#   v1.2.3-preview.4  gives 1.2.3-preview.4
# Any other tag is refused, with one line on standard error that says what a release tag looks like.
#   tools/release-version.sh <tag>
# The release and publish workflows run this as their first step, and pass what it prints to dotnet
# as -p:Version. tools/test-release-version.sh tests it in CI.
set -euo pipefail
export LC_ALL=C

tag=${1-}
# The tag as it can be shown on one line: a tag typed by hand can hold anything.
shown=$(printf '%s' "$tag" | tr -c '[:print:]' '?')
refuse() {
  echo "'$shown' is not a release tag.${1:+ $1} A release tag is the letter v and a version: three numbers" \
    "with dots between them and, for a pre-release, a hyphen and a label in lowercase. Examples: v1.2.3 and v1.2.3-preview.4." >&2
  exit 1
}

# Semantic Versioning 2.0.0, which NuGet follows, without build metadata (+...): NuGet leaves that
# out when it compares versions, so two tags could otherwise mean one version. A number has no
# leading zero. A label is made of parts with dots between them; a part is letters, digits and
# hyphens, and a part of digits only has no leading zero.
number='(0|[1-9][0-9]*)'
part='(0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*)'
pattern="^v$number\.$number\.$number(-$part(\.$part)*)?\$"
[[ $tag =~ $pattern ]] || refuse

version=${tag#v}
numbers=${version%%-*}
label=
if [ "$numbers" != "$version" ]; then label=${version#*-}; fi

# NuGet compares versions without regard to case, so 1.0.0-PREVIEW.1 and 1.0.0-preview.1 are one
# version there and would be two tags here. One spelling only.
if [[ $label =~ [A-Z] ]]; then
  refuse "The label of a pre-release is written in lowercase, because NuGet takes ${version,,} and $version for one version."
fi

# The compiler writes the three numbers into the assembly, where each holds at most 65534.
IFS=. read -r major minor patch <<< "$numbers"
for value in "$major" "$minor" "$patch"; do
  if [ ${#value} -gt 5 ] || [ "$value" -gt 65534 ]; then
    refuse "No number of a version is above 65534."
  fi
done

# nuget.org takes no version longer than this.
if [ ${#version} -gt 64 ]; then
  refuse "A version has at most 64 characters, and this one has ${#version}."
fi

# Every build that is not a release is 0.0.0-dev (src/Directory.Build.props), and every release
# has to be above it. 0.0.0-alpha and 0.0.0-0 would be below, so 0.0.0 is left to that build alone.
if [ "$numbers" = "0.0.0" ]; then
  refuse "A release is above 0.0.0: 0.0.0-dev is the version of a build that is not a release, and every release has to be higher."
fi
echo "$version"
