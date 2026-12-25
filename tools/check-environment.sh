#!/usr/bin/env bash
# Checks that the GitHub environment a publish waits in has the rules that make the wait mean
# something. GitHub creates an environment that a job names when there is none, with no rule on
# it, and a job in such an environment waits for nobody.
#   tools/check-environment.sh <branch> <environment.json> <branch-rules.json>
# <branch>             the one branch that may publish
# <environment.json>   what GitHub answers to GET /repos/{owner}/{repo}/environments/{name}
# <branch-rules.json>  what it answers to GET .../environments/{name}/deployment-branch-policies
# The environment has to have all three:
#   - at least one required reviewer
#   - "Allow administrators to bypass configured protection rules" turned off
#   - "Deployment branches and tags" set to "Selected branches and tags", with one rule: the branch
# Every rule that is missing is named, and the exit code is then 1. The publish workflow runs
# this before the job that waits for approval. tools/test-check-environment.sh tests it in CI.
# It needs perl with JSON::PP, which perl brings.
set -euo pipefail

usage="usage: check-environment.sh <branch> <environment.json> <branch-rules.json>"
[ $# -eq 3 ] || { echo "$usage" >&2; exit 1; }

perl -MJSON::PP -e '
  use strict;
  use warnings;

  my ($branch, $environment_file, $rules_file) = @ARGV;
  sub answer {
    my ($file) = @_;
    open(my $handle, "<:raw", $file) or die "FAIL: $file cannot be read: $!\n";
    local $/;
    my $answer = eval { decode_json(<$handle>) };
    die "FAIL: $file is not an answer from GitHub that can be read.\n" unless ref $answer eq "HASH";
    return $answer;
  }

  my $environment = answer($environment_file);
  die "FAIL: $environment_file does not describe an environment.\n"
    unless defined $environment->{name} && ref $environment->{protection_rules} eq "ARRAY";
  my $name = $environment->{name};
  my @missing;

  my $reviewers = 0;
  for my $rule (@{ $environment->{protection_rules} }) {
    next unless ref $rule eq "HASH" && ($rule->{type} // "") eq "required_reviewers";
    $reviewers += @{ $rule->{reviewers} } if ref $rule->{reviewers} eq "ARRAY";
  }
  push @missing, "It has no required reviewer, so a publish would wait for nobody."
    unless $reviewers > 0;

  if (!exists $environment->{can_admins_bypass}) {
    push @missing, "GitHub does not say whether administrators can bypass its rules.";
  } elsif ($environment->{can_admins_bypass}) {
    push @missing, "Administrators can bypass its rules: \"Allow administrators to bypass configured protection rules\" is on.";
  }

  my $policy = $environment->{deployment_branch_policy};
  my $wanted = "\"Deployment branches and tags\" must be \"Selected branches and tags\" with one rule, the branch $branch.";
  if (ref $policy ne "HASH") {
    push @missing, "Every branch and tag may deploy to it. $wanted";
  } elsif (!$policy->{custom_branch_policies}) {
    push @missing, "Every protected branch may deploy to it. $wanted";
  } else {
    my $rules = answer($rules_file);
    die "FAIL: $rules_file does not list the branch rules of an environment.\n"
      unless ref $rules->{branch_policies} eq "ARRAY";
    my @rules = map { ($_->{type} // "branch") . " " . ($_->{name} // "") } @{ $rules->{branch_policies} };
    push @missing, "These may deploy to it: " . (join(", ", @rules) || "nothing") . ". $wanted"
      unless @rules == 1 && $rules[0] eq "branch $branch";
  }

  if (@missing) {
    print STDERR "FAIL: the environment \x27$name\x27 is not ready for a publish.\n";
    print STDERR "  - $_\n" for @missing;
    exit 1;
  }
  my $people = $reviewers == 1 ? "1 required reviewer" : "$reviewers required reviewers";
  print "Environment OK: \x27$name\x27 has $people, administrators cannot bypass its rules, and only the branch $branch may deploy to it.\n";
' "$@"
