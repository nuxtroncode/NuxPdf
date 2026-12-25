#!/usr/bin/env bash
# Writes the list of changes for the notes of a release: the commits since the release before it.
#   tools/release-notes.sh <tag>
# Run it inside the repository, with the whole history and the tags fetched. "The release before"
# is the nearest tag on an earlier commit in the history of <tag> that tools/release-version.sh
# accepts. A tag that only looks like a release, such as v1.2 or vnext, is passed over, and so is
# another tag on the same commit: nothing says which of the two came first.
# The release workflow runs this. tools/test-release-notes.sh tests it in CI.
set -euo pipefail

here=$(cd "$(dirname "$0")" && pwd)
tag=${1:?usage: release-notes.sh <tag>}
# The tag itself, by the full name of its ref. show-ref --verify looks for exactly that ref; where
# there is none, rev-parse would go on to a branch or a tag named like it, such as the branch
# refs/heads/refs/tags/v1.2.3. Every tag below is named in full as well, never by its short name.
if ! git show-ref --verify --quiet "refs/tags/$tag" || ! commit=$(git rev-parse --verify --quiet "refs/tags/$tag^{commit}"); then
  echo "there is no tag '$tag' in this repository" >&2
  exit 1
fi

previous=
distance=
while read -r candidate; do
  bash "$here/release-version.sh" "$candidate" > /dev/null 2>&1 || continue
  commits=$(git rev-list --count "refs/tags/$candidate..$commit")
  [ "$commits" -gt 0 ] || continue
  if [ -z "$previous" ] || [ "$commits" -lt "$distance" ]; then
    previous=$candidate
    distance=$commits
  fi
done < <(git tag --merged "$commit")

# A commit subject is text someone typed. In the notes of a release, @name in it would send that
# person or team a notification when the release is published. A zero-width space after the @,
# written as &#8203;, stops GitHub from reading a name there and leaves the text as it was to the
# eye. Inside a code span GitHub shows those characters as they are written.
list() { git log --format='- %s (%h)' "$@" | sed 's/@/@\&#8203;/g'; }

if [ -z "$previous" ]; then
  echo "## Changes"
  echo
  list "$commit"
else
  echo "## Changes since $previous"
  echo
  list "refs/tags/$previous..$commit"
fi
