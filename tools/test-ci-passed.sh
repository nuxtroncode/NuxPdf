#!/usr/bin/env bash
# Tests tools/ci-passed.sh with a gh that answers from files written here, in the shape GitHub's API gives
# for a list of runs and for one run. Nothing is asked of GitHub.
#   tools/test-ci-passed.sh
# CI runs it. It needs bash, and perl with JSON::PP, which perl brings.
set -uo pipefail

here=$(cd "$(dirname "$0")" && pwd)
work=$(mktemp -d)
trap 'rm -rf "${work:?}"' EXIT
failed=0
cases=0
problem() { echo "FAIL: $*" >&2; failed=1; }

commit=1111111111111111111111111111111111111111
other=2222222222222222222222222222222222222222
repo=someone/Library

# The gh of these tests: the answer to an address is the file of its name, and without one it fails as gh does.
mkdir "$work/bin" "$work/answers"
cat > "$work/bin/gh" <<'GH'
#!/usr/bin/env bash
[ "$1" = api ] && [ $# -eq 2 ] || { echo "gh was called with: $*" >&2; exit 1; }
echo "$2" >> "$ANSWERS/../asked"
case "$2" in
  "repos/someone/Library/actions/workflows/ci.yml/runs?event=push&branch=main&head_sha=1111111111111111111111111111111111111111&per_page=100") file=list ;;
  repos/someone/Library/actions/runs/*) file=${2##*/} ;;
  *) echo "gh: Not Found (HTTP 404)" >&2; exit 1 ;;
esac
cat "$ANSWERS/$file" 2> /dev/null || { echo "gh: Not Found (HTTP 404)" >&2; exit 1; }
GH
chmod +x "$work/bin/gh"

# run <id> <status> <conclusion, as JSON> [<field> <its value>]...: what GitHub says of a run, with some fields changed.
run() {
  local id=$1 status=$2 conclusion=$3 event=push branch=main sha=$commit path=.github/workflows/ci.yml from=$repo in=$repo
  shift 3
  while [ $# -gt 0 ]; do local "$1=$2"; shift 2; done
  printf '{"id":%s,"event":"%s","head_branch":"%s","head_sha":"%s","path":"%s","status":"%s","conclusion":%s,"run_attempt":2,"repository":{"full_name":"%s"},"head_repository":{"full_name":"%s"}}' \
    "$id" "$event" "$branch" "$sha" "$path" "$status" "$conclusion" "$in" "$from" > "$work/answers/$id"
}
# list <id>...: the runs GitHub lists. The list says that each of them succeeded, which must not count.
list() {
  local id runs=""
  for id in "$@"; do runs+="${runs:+,}{\"id\":$id,\"status\":\"completed\",\"conclusion\":\"success\"}"; done
  printf '{"total_count":%s,"workflow_runs":[%s]}' $# "$runs" > "$work/answers/list"
}
# asked <what is tested> <expected exit code> <words of the answer> [<argument>]...; then the answers are taken away.
asked() {
  local what=$1 expected=$2 words=$3 said status=0
  shift 3
  [ $# -gt 0 ] || set -- "$commit" main "$repo"
  cases=$((cases + 1))
  said=$(PATH="$work/bin:$PATH" ANSWERS="$work/answers" bash "$here/ci-passed.sh" "$@" 2>&1) || status=$?
  [ "$status" -eq "$expected" ] || problem "$what: exit code $status, expected $expected. It said: $said"
  case "$said" in *"$words"*) ;; *) problem "$what: it did not say '$words'. It said: $said" ;; esac
  rm -f "$work"/answers/*
}

list 7; run 7 completed '"success"'
asked "a run that succeeded" 0 "succeeded for the commit $commit: https://github.com/$repo/actions/runs/7 (attempt 2)"
list
asked "no run" 1 "There is no CI run of main"
for status in queued in_progress waiting requested pending; do
  list 7; run 7 "$status" null
  asked "a run that is $status" 1 "has not ended"
done
for conclusion in '"failure"' '"cancelled"' '"timed_out"' '"skipped"' '"neutral"' '"action_required"' '"startup_failure"' null; do
  list 7; run 7 completed "$conclusion"
  asked "a run that ended with $conclusion" 1 "did not succeed"
done
list 7; run 7 in_progress '"success"'
asked "a new attempt of a run that had succeeded" 1 "has not ended"

# Runs that say nothing of this commit on main, should GitHub list one.
for change in "event pull_request" "event workflow_dispatch" "event workflow_call" "branch other" "branch refs/tags/main" "sha $other" \
  "path .github/workflows/other.yml" "from fork/Library" "in fork/Library"; do
  list 7; run 7 completed '"success"' $change
  asked "a run with the $change" 1 "There is no CI run of main"
done
list 7 8; run 7 completed '"success"' event pull_request; run 8 completed '"success"'
asked "a run that counts beside one that does not" 0 "runs/8 "

# Two runs for one commit: both have to have succeeded.
list 7 8; run 7 completed '"success"'; run 8 completed '"failure"'
asked "one that succeeded and one that failed" 1 "runs/8 (attempt 2) ended with 'failure'"
list 7 8; run 7 in_progress null; run 8 completed '"success"'
asked "one that succeeded and one that runs" 1 "has not ended"
list 7 8; run 7 completed '"success"'; run 8 completed '"success"'
asked "two that succeeded" 0 "succeeded"

# What cannot be said is a refusal too.
asked "no answer to the list" 2 "GitHub did not answer"
list 7
asked "no answer to the run" 2 "GitHub did not answer"
echo "<html>" > "$work/answers/list"
asked "a list that is not JSON" 2 "cannot be read"
: > "$work/answers/list"
asked "an empty answer" 2 "cannot be read"
echo '{"message":"Something else"}' > "$work/answers/list"
asked "an answer without runs" 2 "gave no list"
echo '{"total_count":101,"workflow_runs":[]}' > "$work/answers/list"
asked "a list that is not whole" 2 "lists 101 runs"
echo '{"total_count":1,"workflow_runs":[{}]}' > "$work/answers/list"
asked "a run without an id" 2 "without an id"
list 7; echo '{}' > "$work/answers/7"
asked "a run that says nothing of itself" 1 "There is no CI run of main"
asked "no arguments but one" 2 "usage" "$commit"
asked "a short commit" 2 "not the full id" 1111111 main "$repo"
asked "a branch with another question in it" 2 "not the name of a branch" "$commit" "main&event=pull_request" "$repo"
asked "a repository that is none" 2 "not a repository" "$commit" main Library
grep -q "event=push&branch=main&head_sha=$commit" "$work/asked" || problem "GitHub was never asked for the runs of the commit"

if [ "$failed" -ne 0 ]; then exit 1; fi
echo "ci-passed.sh OK: $cases cases."
