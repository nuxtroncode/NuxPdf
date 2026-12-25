#!/usr/bin/env bash
# Tests tools/release-notes.sh in a small repository it makes for itself: which tag counts as the
# release before, and which commits are listed.
#   tools/test-release-notes.sh
# CI runs it. It needs git and bash.
set -uo pipefail

here=$(cd "$(dirname "$0")" && pwd)
repo=$(mktemp -d)
trap 'rm -rf "$repo"' EXIT
failed=0
problem() { echo "FAIL: $*" >&2; failed=1; }

git -C "$repo" init --quiet --initial-branch=main
git -C "$repo" config user.name "Test"
git -C "$repo" config user.email "test@example.invalid"
git -C "$repo" config commit.gpgsign false
git -C "$repo" config tag.gpgsign false
commit() { git -C "$repo" commit --quiet --allow-empty -m "$1"; }
short() { git -C "$repo" log -1 --format=%h "$1"; }

# main:  first - second (v0.1.0) - third (v0.2, not a release) - fourth (v0.2.0; vnext, not a release)
#        - fifth (v0.3.0-preview.1, v0.3.0) - sixth (v0.4.0) - seventh, with @names in its subject (v0.5.0)
# side:  from second: aside (v0.9.0), never merged into main
commit "First change"
commit "Second change"
git -C "$repo" tag v0.1.0
commit "Third change"
git -C "$repo" tag v0.2
commit "Fourth change"
git -C "$repo" tag -a v0.2.0 -m "0.2.0"
git -C "$repo" tag vnext
commit "Fifth change"
git -C "$repo" tag -a v0.3.0-preview.1 -m "0.3.0 preview 1"
git -C "$repo" tag v0.3.0
commit "Sixth change"
git -C "$repo" tag v0.4.0
commit 'Thanks @octocat and @github/docs: `@types/node`, a@b.example'
git -C "$repo" tag v0.5.0
git -C "$repo" checkout --quiet -b side v0.1.0
commit "A change that main never got"
git -C "$repo" tag v0.9.0
git -C "$repo" checkout --quiet main

# notes <tag> <expected text>
notes() {
  local tag=$1 expected=$2 actual
  if ! actual=$(cd "$repo" && bash "$here/release-notes.sh" "$tag" 2>&1); then
    problem "the notes for $tag could not be written: $actual"
    return
  fi
  [ "$actual" = "$expected" ] || problem "the notes for $tag are:
$actual
expected:
$expected"
}

notes v0.1.0 "## Changes

- Second change ($(short v0.1.0))
- First change ($(short v0.1.0~1))"

# The tag v0.2 is nearer than v0.1.0 and is not a release, and neither is vnext; v0.3.0 and later
# come after v0.2.0; v0.9.0 is on a branch that is not in its history.
notes v0.2.0 "## Changes since v0.1.0

- Fourth change ($(short v0.2.0))
- Third change ($(short v0.2.0~1))"

# The release before is the nearest one, not the first or the highest. Two tags on one commit
# get the same list: neither is the release before the other.
notes v0.3.0-preview.1 "## Changes since v0.2.0

- Fifth change ($(short v0.3.0))"

notes v0.3.0 "## Changes since v0.2.0

- Fifth change ($(short v0.3.0))"

notes v0.9.0 "## Changes since v0.1.0

- A change that main never got ($(short v0.9.0))"

# Two release tags are on the commit before v0.4.0; either is the release before, and the list is the same.
actual=$(cd "$repo" && bash "$here/release-notes.sh" v0.4.0 2>&1)
case "$actual" in
  "## Changes since v0.3.0"*"

- Sixth change ($(short v0.4.0))") ;;
  *) problem "the notes for v0.4.0 are:
$actual" ;;
esac

# A name after an @ in a commit subject must not notify anybody when the release is published:
# every @ is followed by a zero-width space, written &#8203;, and nothing else of the subject changes.
notes v0.5.0 "## Changes since v0.4.0

- Thanks @&#8203;octocat and @&#8203;github/docs: \`@&#8203;types/node\`, a@&#8203;b.example ($(short v0.5.0))"
for tag in v0.1.0 v0.2.0 v0.3.0 v0.4.0 v0.5.0 v0.9.0; do
  if (cd "$repo" && bash "$here/release-notes.sh" "$tag") | grep -q -E '@($|[^&]|&[^#])'; then
    problem "the notes for $tag hold an @ that GitHub could read as a mention"
  fi
done

if (cd "$repo" && bash "$here/release-notes.sh" v7.7.7 > /dev/null 2>&1); then
  problem "a tag that does not exist was given notes"
fi

# A branch and a tag that are named like the full name of a tag are not that tag. git would take
# the name refs/tags/v7.7.7 for the branch refs/heads/refs/tags/v7.7.7, and refs/tags/v7.7.8 for
# the tag refs/tags/refs/tags/v7.7.8.
git -C "$repo" branch refs/tags/v7.7.7 v0.1.0
git -C "$repo" tag refs/tags/v7.7.8 v0.1.0
for tag in v7.7.7 v7.7.8; do
  if ! git -C "$repo" rev-parse --verify --quiet "refs/tags/$tag^{commit}" > /dev/null 2>&1; then
    problem "the test's ref named like refs/tags/$tag is not what git takes that name for, so the case after it shows nothing"
  fi
  if (cd "$repo" && bash "$here/release-notes.sh" "$tag" > /dev/null 2>&1); then
    problem "a ref named like the full name of the tag $tag was given notes, and there is no such tag"
  fi
done

if [ "$failed" -ne 0 ]; then exit 1; fi
echo "release-notes.sh OK."
