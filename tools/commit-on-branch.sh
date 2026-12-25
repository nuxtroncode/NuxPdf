#!/usr/bin/env bash
# Says whether a branch itself was ever at a commit: whether the commit is on the branch's
# first-parent line.
#   tools/commit-on-branch.sh <commit: its full id> <branch: its full name, refs/remotes/origin/main>
# The release and publish workflows ask this of a tagged commit and main, and release nothing
# else. tools/test-commit-on-branch.sh tests it in CI.
#
# "In the history of main" is not enough. A pull request that is merged with a merge commit brings
# its own commits into the history of main, and main was never at any of them: nobody reviewed or
# tested the repository as it was in the middle of that pull request. What main itself was at is
# the line that leads from its newest commit back through the first parent of each commit: every
# merge commit and every squashed pull request, and none of the commits a merge brought in.
#
# One thing this cannot tell: a pull request merged by rebasing puts each of its commits on that
# line, the ones in the middle too. docs/releasing.md asks the owner to allow squash merging only,
# and then every commit on the line is a state that was reviewed.
#
# Both arguments are given in full, and nothing else is taken for them. git looks a short name up
# in several places, and among the tags before the branches: a tag named origin/main would stand
# in for the branch origin/main, and anyone who can push a tag can put it on any commit. So the
# commit is its id, all 40 characters, and the branch is the name of its ref, which is read as
# exactly that ref or not at all.
#
# The exit code is
#   0  the branch was at the commit
#   1  it was not; standard error says whether the commit is in the branch's history at all
#   2  it cannot be said: an argument that is not given in full, no such commit or branch here, or
#      a repository without its whole history
set -euo pipefail
export LC_ALL=C
# The history is read as it is stored. A clone can hold replacement objects (refs/replace/), which
# make git show another commit in a commit's place: with one, a commit that main was never at can
# be made to look like one it was at. The workflows' clones hold none; this makes sure of it.
export GIT_NO_REPLACE_OBJECTS=1

usage="usage: commit-on-branch.sh <commit: its full id> <branch: its full name, refs/remotes/origin/main>"
stop() { echo "$*" >&2; exit 2; }
[ "$#" -eq 2 ] || stop "$usage"
commit=$1
branch=$2

[[ "$commit" =~ ^[0-9a-f]{40}$ ]] \
  || stop "The commit has to be given as its full id, 40 characters, not '$commit': a name can be a tag or a branch that someone made."
case "$branch" in
  refs/remotes/?* | refs/heads/?*) ;;
  *) stop "The branch has to be given by its full name, such as refs/remotes/origin/main or refs/heads/main, not '$branch': git looks a short name up among the tags first, so a tag of that name would be taken for the branch." ;;
esac
# In what this says, the branch has the name people call it by.
name=${branch#refs/remotes/}
name=${name#refs/heads/}

git rev-parse --git-dir > /dev/null 2>&1 || stop "This is not a git repository."
# Grafts change a commit's parents in the same way as a replacement, and no setting turns them off.
grafts=$(git rev-parse --git-path info/grafts)
[ ! -s "$grafts" ] \
  || stop "This repository has grafts ($grafts), which change the history that git shows. It cannot say what a branch was at."
# With part of the history, the line ends where the part ends, and an older commit would be taken
# for one the branch was never at.
[ "$(git rev-parse --is-shallow-repository)" = false ] \
  || stop "This repository holds only part of its history, so it cannot say what $name was at. It has to be fetched whole (fetch-depth: 0)."
# The object with this id, which has to be a commit. git reads 40 such characters as an id before
# it looks for anything of that name.
[ "$(git cat-file -t "$commit" 2> /dev/null)" = commit ] || stop "There is no commit $commit here."
# The ref with exactly this name. show-ref --verify looks nowhere else; rev-parse would go on to a
# tag or a branch named like it, such as refs/tags/refs/remotes/origin/main.
tip=$(git show-ref --verify --hash "$branch" 2> /dev/null) || stop "There is no branch $branch here."
[ "$(git cat-file -t "$tip" 2> /dev/null)" = commit ] || stop "$branch does not name a commit."

# Counted, not searched with a reader that stops at the first match: that would end git early.
# Whole ids are compared, as whole lines.
on_line=$(git rev-list --first-parent "$tip" | grep -c -x -F "$commit" || true)
if [ "$on_line" -eq 1 ]; then
  echo "Commit $commit is on the first-parent line of $name: $name itself was at it."
  exit 0
fi
if git merge-base --is-ancestor "$commit" "$tip"; then
  echo "Commit $commit is in the history of $name, but $name itself was never at it: it came in with a merge, as one of the commits of what was merged. The commit to release is the merge." >&2
else
  echo "Commit $commit is not in the history of $name." >&2
fi
exit 1
