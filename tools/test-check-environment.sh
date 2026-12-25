#!/usr/bin/env bash
# Tests tools/check-environment.sh with answers written here, in the shape GitHub's API gives for
# an environment and for its branch rules.
#   tools/test-check-environment.sh
# CI runs it. It needs bash, and perl with JSON::PP, which perl brings.
set -uo pipefail

here=$(cd "$(dirname "$0")" && pwd)
work=$(mktemp -d)
trap 'rm -rf "${work:?}"' EXIT
failed=0
cases=0
problem() { echo "FAIL: $*" >&2; failed=1; }

# The parts an answer is put together from.
reviewer='{"id":1,"node_id":"x","prevent_self_review":false,"type":"required_reviewers","reviewers":[{"type":"User","reviewer":{"login":"someone","id":2}}]}'
two_reviewers='{"id":1,"node_id":"x","prevent_self_review":true,"type":"required_reviewers","reviewers":[{"type":"User","reviewer":{"login":"someone","id":2}},{"type":"Team","reviewer":{"slug":"core","id":3}}]}'
no_reviewers='{"id":1,"node_id":"x","prevent_self_review":false,"type":"required_reviewers","reviewers":[]}'
branch_rule='{"id":4,"node_id":"y","type":"branch_policy"}'
wait_timer='{"id":5,"node_id":"z","type":"wait_timer","wait_timer":30}'
selected='{"protected_branches":false,"custom_branch_policies":true}'
protected='{"protected_branches":true,"custom_branch_policies":false}'

# environment <protection rules> <can administrators bypass> <deployment branch policy>
environment() {
  printf '{"id":9,"node_id":"e","name":"nuget","url":"https://api.github.com/x","protection_rules":[%s],%s"deployment_branch_policy":%s}' \
    "$1" "${2:+\"can_admins_bypass\":$2,}" "$3" > "$work/environment.json"
}
# rules <branch rules>
rules() { printf '{"total_count":0,"branch_policies":[%s]}' "$1" > "$work/rules.json"; }
main_only='{"id":6,"node_id":"r","name":"main","type":"branch"}'

check() { bash "$here/check-environment.sh" "$@" > "$work/output" 2> "$work/errors"; }
accepted() {
  local what=$1
  cases=$((cases + 1))
  check main "$work/environment.json" "$work/rules.json" || problem "$what: refused. It said: $(cat "$work/errors")"
}
# refused <what is tested> <words the reason must contain>...
refused() {
  local what=$1 reason
  shift
  cases=$((cases + 1))
  if check main "$work/environment.json" "$work/rules.json"; then problem "$what: accepted"; return; fi
  for reason in "$@"; do
    grep -q -F -- "$reason" "$work/errors" || problem "$what: refused, but it did not say '$reason'. It said: $(cat "$work/errors")"
  done
}
# Only what is wrong is named.
silent_on() { if grep -q -F -- "$1" "$work/errors"; then problem "the last case also said '$1': $(cat "$work/errors")"; fi; }

environment "$branch_rule,$reviewer" false "$selected"; rules "$main_only"
accepted "a reviewer, no bypass, and the branch main alone"
grep -q -F "Environment OK: 'nuget' has 1 required reviewer, administrators cannot bypass its rules, and only the branch main may deploy to it." "$work/output" \
  || problem "the environment that is ready was not described: $(cat "$work/output")"

environment "$wait_timer,$branch_rule,$two_reviewers" false "$selected"; rules "$main_only"
accepted "two reviewers and a wait timer"

# A rule for main that says nothing of its type is a branch rule: GitHub's rules were branches only at first.
environment "$branch_rule,$reviewer" false "$selected"; rules '{"id":6,"node_id":"r","name":"main"}'
accepted "a rule for main without a type"

environment "$branch_rule" false "$selected"; rules "$main_only"
refused "no reviewer" "It has no required reviewer"
silent_on "Administrators"
silent_on "may deploy to it"

environment "$branch_rule,$no_reviewers" false "$selected"; rules "$main_only"
refused "a reviewer rule that names nobody" "It has no required reviewer"

environment "$branch_rule,$wait_timer" false "$selected"; rules "$main_only"
refused "a wait timer and no reviewer" "It has no required reviewer"

environment "$branch_rule,$reviewer" true "$selected"; rules "$main_only"
refused "administrators can bypass" "Administrators can bypass its rules"
silent_on "required reviewer"

environment "$branch_rule,$reviewer" "" "$selected"; rules "$main_only"
refused "nothing said about administrators" "GitHub does not say whether administrators can bypass its rules"

environment "$reviewer" false null; rules ""
refused "no branch restriction" "Every branch and tag may deploy to it" "one rule, the branch main"

environment "$branch_rule,$reviewer" false "$protected"; rules ""
refused "protected branches only" "Every protected branch may deploy to it"

environment "$branch_rule,$reviewer" false "$selected"; rules ""
refused "selected branches with no rule" "These may deploy to it: nothing."

environment "$branch_rule,$reviewer" false "$selected"; rules "$main_only,"'{"id":7,"node_id":"s","name":"release/*","type":"branch"}'
refused "main and another branch" "These may deploy to it: branch main, branch release/*."

environment "$branch_rule,$reviewer" false "$selected"; rules '{"id":6,"node_id":"r","name":"main","type":"tag"}'
refused "a tag called main" "These may deploy to it: tag main."

environment "$branch_rule,$reviewer" false "$selected"; rules '{"id":6,"node_id":"r","name":"mai*","type":"branch"}'
refused "a pattern that main matches" "These may deploy to it: branch mai*."

environment "$branch_rule,$reviewer" false "$selected"; rules '{"id":6,"node_id":"r","name":"development","type":"branch"}'
refused "another branch than main" "These may deploy to it: branch development."

# The environment GitHub makes by itself when a job names one that does not exist.
environment "" true null; rules ""
refused "an environment with no rule at all" "It has no required reviewer" "Administrators can bypass its rules" "Every branch and tag may deploy to it"

# The branch that may publish is the one the caller names.
environment "$branch_rule,$reviewer" false "$selected"; rules "$main_only"
cases=$((cases + 1))
if bash "$here/check-environment.sh" trunk "$work/environment.json" "$work/rules.json" > /dev/null 2> "$work/errors"; then
  problem "an environment for main was accepted for the branch trunk"
fi
grep -q -F "one rule, the branch trunk" "$work/errors" || problem "the branch asked for was not named: $(cat "$work/errors")"

# Answers that are no description of an environment.
printf '{"message":"Not Found","documentation_url":"https://docs.github.com/rest","status":"404"}' > "$work/environment.json"; rules "$main_only"
refused "the answer for an environment that does not exist" "does not describe an environment"

printf 'not json' > "$work/environment.json"; rules "$main_only"
refused "an answer that is not JSON" "is not an answer from GitHub that can be read"

environment "$branch_rule,$reviewer" false "$selected"; printf '{"message":"Not Found"}' > "$work/rules.json"
refused "branch rules that could not be fetched" "does not list the branch rules of an environment"

cases=$((cases + 1))
if bash "$here/check-environment.sh" main "$work/environment.json" > /dev/null 2>&1; then
  problem "the check ran with an argument missing"
fi

if [ "$failed" -ne 0 ]; then exit 1; fi
echo "check-environment.sh OK: $cases cases."
