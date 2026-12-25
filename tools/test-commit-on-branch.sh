#!/usr/bin/env bash
# Tests tools/commit-on-branch.sh in a small repository it makes for itself, with each of the
# three ways GitHub merges a pull request, and with tags and branches whose names are made to be
# taken for something else.
#   tools/test-commit-on-branch.sh
# CI runs it. It needs git and bash, and perl with Digest::SHA, which perl brings, to find two
# commits whose ids start alike.
set -uo pipefail

here=$(cd "$(dirname "$0")" && pwd)
work=$(mktemp -d)
trap 'rm -rf "${work:?}"' EXIT
repo="$work/repo"
failed=0
cases=0
problem() { echo "FAIL: $*" >&2; failed=1; }

mkdir "$repo"
git -C "$repo" init --quiet --initial-branch=main --object-format=sha1
git -C "$repo" config user.name "Test"
git -C "$repo" config user.email "test@example.invalid"
git -C "$repo" config commit.gpgsign false
git -C "$repo" config tag.gpgsign false
commit() { git -C "$repo" commit --quiet --allow-empty -m "$1"; git -C "$repo" tag "$2"; }

# main:    first - second - merge - squashed - rebased-1 - rebased-2 - last
# feature: from second: feature-1 - feature-2, merged into main with the merge commit "merge"
# other:   from second: other-1, never merged
# "squashed" stands for a pull request merged by squashing: one new commit on main.
# "rebased-1" and "rebased-2" stand for one merged by rebasing: its commits, one after the other.
commit "First change" first
commit "Second change" second
git -C "$repo" checkout --quiet -b feature
commit "A pull request, its first commit" feature-1
commit "A pull request, its second commit" feature-2
git -C "$repo" checkout --quiet -b other second
commit "A change that main never got" other-1
git -C "$repo" checkout --quiet main
git -C "$repo" merge --quiet --no-ff -m "Merge the pull request" feature
git -C "$repo" tag merge
commit "A pull request, squashed" squashed
commit "A rebased pull request, its first commit" rebased-1
commit "A rebased pull request, its second commit" rebased-2
commit "Last change" last
git -C "$repo" tag -a release -m "A tag that is an object of its own" squashed

# asked <what is tested> <expected exit code> <words the answer must contain> <commit> <branch> [<repository>]
asked() {
  local what=$1 expected=$2 words=$3 commit=$4 branch=$5 where=${6:-$repo} said status=0
  cases=$((cases + 1))
  said=$(cd "$where" && bash "$here/commit-on-branch.sh" "$commit" "$branch" 2>&1) || status=$?
  [ "$status" -eq "$expected" ] || problem "$what: exit code $status, expected $expected. It said: $said"
  case "$said" in
    *"$words"*) ;;
    *) problem "$what: it did not say '$words'. It said: $said" ;;
  esac
}
# The id of the commit that one of the tags above is on.
id() { git -C "$repo" rev-parse --verify "refs/tags/$1^{commit}"; }
main=refs/heads/main

asked "the newest commit of the branch" 0 "Commit $(id last) is on the first-parent line of main: main itself was at it" "$(id last)" "$main"
asked "the first commit of the branch" 0 "main itself was at it" "$(id first)" "$main"
asked "a merge commit" 0 "main itself was at it" "$(id merge)" "$main"
asked "a squashed pull request" 0 "main itself was at it" "$(id squashed)" "$main"
asked "the commit before a pull request was merged" 0 "main itself was at it" "$(id second)" "$main"

# The commits a merge brought in are behind main, and main was never at them.
asked "the first commit of a merged pull request" 1 "main itself was never at it: it came in with a merge" "$(id feature-1)" "$main"
asked "the last commit of a merged pull request" 1 "main itself was never at it: it came in with a merge" "$(id feature-2)" "$main"
asked "a commit of a branch that was never merged" 1 "is not in the history of main" "$(id other-1)" "$main"

# What the rule cannot tell from a reviewed state: the middle of a pull request merged by rebasing.
asked "a commit from the middle of a rebased pull request" 0 "main itself was at it" "$(id rebased-1)" "$main"

# Another branch has its own line.
asked "a commit of the pull request, asked of its own branch" 0 "feature itself was at it" "$(id feature-1)" refs/heads/feature
asked "the merge commit, asked of the branch that was merged" 1 "is not in the history of feature" "$(id merge)" refs/heads/feature

# The commit is given as its full id and as nothing else: a name can be a tag or a branch that
# someone made, and the start of an id can be the start of another.
asked "a commit named by a tag" 2 "has to be given as its full id" last "$main"
asked "a commit named by a branch" 2 "has to be given as its full id" main "$main"
asked "a commit named HEAD" 2 "has to be given as its full id" HEAD "$main"
asked "a commit named by the start of its id" 2 "has to be given as its full id" "$(git -C "$repo" rev-parse --short=12 "refs/tags/last^{commit}")" "$main"
asked "a commit id in capital letters" 2 "has to be given as its full id" "$(id last | tr a-f A-F)" "$main"
asked "no commit" 2 "has to be given as its full id" "" "$main"
asked "the id of a tag that is an object, not of its commit" 2 "There is no commit" "$(git -C "$repo" rev-parse --verify refs/tags/release)" "$main"
asked "a commit that does not exist" 2 "There is no commit" 0123456789abcdef0123456789abcdef01234567 "$main"

# The branch is given by the full name of its ref and by nothing else.
asked "a branch by its short name" 2 "has to be given by its full name" "$(id last)" main
asked "no branch" 2 "has to be given by its full name" "$(id last)" ""
asked "a tag in place of the branch" 2 "has to be given by its full name" "$(id last)" refs/tags/last
asked "a branch that does not exist" 2 "There is no branch refs/heads/nowhere" "$(id last)" refs/heads/nowhere
mkdir "$work/empty"
asked "a folder that is no repository" 2 "This is not a git repository" "$(id last)" "$main" "$work/empty"

said=$(cd "$repo" && bash "$here/commit-on-branch.sh" "$(id last)" 2>&1); status=$?
cases=$((cases + 1))
[ "$status" -eq 2 ] || problem "one argument only: exit code $status, expected 2. It said: $said"

# Two commits whose ids start with the same seven characters, one on a branch and one beside it.
# Ids are compared whole: the one beside the branch is not taken for the one on it.
cat > "$work/near.pl" <<'PERL'
use strict;
use warnings;
use Digest::SHA qw(sha1_hex);

my ($tree, $parent, $folder) = @ARGV;
my $who = 'Test <test@example.invalid> 1700000000 +0000';
sub written { my ($message) = @_; return "tree $tree\nparent $parent\nauthor $who\ncommitter $who\n\n$message\n"; }
sub start { my ($commit) = @_; return substr(sha1_hex('commit ' . length($commit) . "\0" . $commit), 0, 7); }
sub keep { my ($name, $commit) = @_; open(my $file, '>:raw', "$folder/$name") or die "cannot write $name: $!\n"; print $file $commit; close($file); }

my %on;
for my $number (1 .. 65536) { my $commit = written("On the branch, $number"); $on{start($commit)} = $commit; }
for my $number (1 .. 20_000_000) {
    my $commit = written("Beside the branch, $number");
    my $twin = $on{start($commit)} or next;
    keep('on', $twin);
    keep('beside', $commit);
    exit 0;
}
die "no two commits were found whose ids start alike\n";
PERL
if perl "$work/near.pl" "$(git -C "$repo" rev-parse --verify "refs/tags/first^{tree}")" "$(id first)" "$work" 2> "$work/near-errors"; then
  on=$(git -C "$repo" hash-object -t commit -w "$work/on")
  beside=$(git -C "$repo" hash-object -t commit -w "$work/beside")
  git -C "$repo" update-ref refs/heads/near "$on"
  if [ "$on" = "$beside" ] || [ "${on:0:7}" != "${beside:0:7}" ]; then
    problem "the test did not make two commits whose ids start with the same seven characters: $on and $beside"
  fi
  asked "a commit of a branch, with another commit whose id starts like its own" 0 "near itself was at it" "$on" refs/heads/near
  asked "a commit beside a branch whose id starts like the id of one on it" 1 "Commit $beside is not in the history of near" "$beside" refs/heads/near
else
  problem "the test could not make two commits whose ids start alike: $(cat "$work/near-errors")"
fi

# As the workflows have it: a copy with the whole history, and the branch as it is fetched.
origin=refs/remotes/origin/main
git clone --quiet "file://$repo" "$work/whole"
asked "in a copy with the whole history, a commit of the branch" 0 "origin/main itself was at it" "$(id squashed)" "$origin" "$work/whole"
asked "in a copy with the whole history, a commit a merge brought in" 1 "came in with a merge" "$(id feature-2)" "$origin" "$work/whole"
asked "in a copy with the whole history, the branch by its short name" 2 "has to be given by its full name" "$(id squashed)" origin/main "$work/whole"

# A tag named origin/main, on the pull request's last commit. git takes the short name origin/main
# for this tag, not for the branch, and the pull request's commits are on the tag's own line. The
# branch is asked for by its full name, so the tag changes nothing.
git -C "$work/whole" tag origin/main "$(id feature-2)"
if [ "$(git -C "$work/whole" rev-parse --verify --quiet "origin/main^{commit}" 2> /dev/null)" != "$(id feature-2)" ]; then
  problem "the test's tag named origin/main is not what git takes the short name origin/main for, so the cases after it show nothing"
fi
asked "with a tag named origin/main on a pull request's commit, that commit" 1 "origin/main itself was never at it: it came in with a merge" "$(id feature-2)" "$origin" "$work/whole"
asked "with a tag named origin/main on a pull request's commit, the commit before it" 1 "came in with a merge" "$(id feature-1)" "$origin" "$work/whole"
asked "with a tag named origin/main on a pull request's commit, the newest commit of the branch" 0 "origin/main itself was at it" "$(id last)" "$origin" "$work/whole"

# Tags named like the full name of a branch: refs/tags/refs/remotes/origin/main beside the branch,
# and refs/tags/refs/remotes/origin/gone where there is no such branch. git would take the second
# one for the name refs/remotes/origin/gone; the script must find no branch.
git -C "$work/whole" tag refs/remotes/origin/main "$(id feature-2)"
git -C "$work/whole" tag refs/remotes/origin/gone "$(id feature-2)"
if [ "$(git -C "$work/whole" rev-parse --verify --quiet "refs/remotes/origin/gone^{commit}" 2> /dev/null)" != "$(id feature-2)" ]; then
  problem "the test's tag named refs/remotes/origin/gone is not what git takes that name for, so the case after it shows nothing"
fi
asked "with a tag named like the branch's full name, a commit a merge brought in" 1 "came in with a merge" "$(id feature-2)" "$origin" "$work/whole"
asked "a tag named like the full name of a branch that is not there" 2 "There is no branch refs/remotes/origin/gone" "$(id feature-2)" refs/remotes/origin/gone "$work/whole"

# A tag named like the id of a commit that main never got, put on main's newest commit. The id
# still means the commit.
git -C "$work/whole" update-ref "refs/tags/$(id other-1)" "$(id last)"
asked "with a tag on the branch named like the id of a commit beside it, that commit" 1 "Commit $(id other-1) is not in the history of origin/main" "$(id other-1)" "$origin" "$work/whole"

# Replacement objects and grafts make git show a history that nobody pushed. In a copy where the
# branch's newest commit is replaced by a pull request's commit, git puts the commit before that
# one on the branch's line. The script reads the history as it is stored, and refuses grafts.
git clone --quiet "file://$repo" "$work/replaced"
git -C "$work/replaced" replace "$(id last)" "$(id feature-2)"
if [ "$(git -C "$work/replaced" rev-list --first-parent "$origin" | grep -c -x -F "$(id feature-1)" || true)" -ne 1 ]; then
  problem "the test's replacement does not put a pull request's commit on the line that git shows, so the cases after it show nothing"
fi
asked "in a copy where the newest commit is replaced, a commit a merge brought in" 1 "came in with a merge" "$(id feature-1)" "$origin" "$work/replaced"
asked "in a copy where the newest commit is replaced, the newest commit" 0 "origin/main itself was at it" "$(id last)" "$origin" "$work/replaced"
git clone --quiet "file://$repo" "$work/grafted"
echo "$(id last) $(id feature-2)" > "$work/grafted/.git/info/grafts"
asked "in a copy with grafts" 2 "has grafts" "$(id feature-1)" "$origin" "$work/grafted"

# A copy with part of the history must not answer: its line ends early, and an older commit of
# the branch would be taken for one it was never at.
git clone --quiet --depth 2 "file://$repo" "$work/part"
asked "in a copy with part of the history, the newest commit" 2 "holds only part of its history" "$(id last)" "$origin" "$work/part"
asked "in a copy with part of the history, an older commit" 2 "holds only part of its history" "$(id first)" "$origin" "$work/part"

if [ "$failed" -ne 0 ]; then exit 1; fi
echo "commit-on-branch.sh OK: $cases cases."
