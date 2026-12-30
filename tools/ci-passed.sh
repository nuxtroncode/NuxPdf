#!/usr/bin/env bash
# Says whether the full CI run of a branch succeeded for exactly one commit, by asking GitHub.
#   tools/ci-passed.sh <commit: its full id> <branch> <owner/repository>
# The release workflow asks this of the tagged commit and main, and does not run the tests a second
# time. tools/test-ci-passed.sh tests it in CI.
#
# Only one kind of run counts: of .github/workflows/ci.yml of this repository itself, started by a push
# to the branch, on that commit. That run does every test in full. The run of a pull request is shorter,
# and one started by hand is on Windows alone, so neither says enough, whatever became of it.
#
# A run that was run again is one run with several attempts, and GitHub gives the state of the latest. The
# list of runs is used only to find them: each is then asked for by its id, so that an attempt that has just
# begun is seen. Should there be more than one run for the commit, every one of them has to have succeeded.
#
# The exit code is
#   0  it succeeded
#   1  it did not: there is no such run, it has not ended, or it ended in another way; standard error says
#      which, and what to do
#   2  it cannot be said: a wrong argument, no answer from GitHub, or one that cannot be read
# So anything but a run that is known to have succeeded is a refusal.
# It needs gh with a token that may read the runs (actions: read), and perl with JSON::PP, which perl brings.
set -euo pipefail
export LC_ALL=C

usage="usage: ci-passed.sh <commit: its full id> <branch> <owner/repository>"
[ $# -eq 3 ] || { echo "$usage" >&2; exit 2; }
[[ $1 =~ ^[0-9a-f]{40}$ ]] || { echo "'$1' is not the full id of a commit. $usage" >&2; exit 2; }
[[ $2 =~ ^[A-Za-z0-9._/-]+$ ]] || { echo "'$2' is not the name of a branch. $usage" >&2; exit 2; }
[[ $3 =~ ^[A-Za-z0-9._-]+/[A-Za-z0-9._-]+$ ]] || { echo "'$3' is not a repository. $usage" >&2; exit 2; }

exec perl -MJSON::PP -e '
  use strict;
  use warnings;

  my ($commit, $branch, $repository) = @ARGV;
  my $workflow = ".github/workflows/ci.yml";
  sub stop { my ($code, $why) = @_; print STDERR "$why\n"; exit $code; }
  sub asked {
    my ($address) = @_;
    open(my $gh, "-|", "gh", "api", $address) or stop(2, "gh could not be started: $!");
    my $text = do { local $/; <$gh> };
    close($gh) or stop(2, "GitHub did not answer at $address.");
    my $answer = eval { decode_json($text // "") };
    stop(2, "What GitHub answered at $address cannot be read.") unless ref $answer eq "HASH";
    return $answer;
  }

  my $list = asked("repos/$repository/actions/workflows/ci.yml/runs?event=push&branch=$branch&head_sha=$commit&per_page=100");
  my $found = $list->{workflow_runs};
  stop(2, "GitHub gave no list of runs for the commit $commit.") unless ref $found eq "ARRAY" && defined $list->{total_count};
  stop(2, "GitHub lists $list->{total_count} runs for the commit $commit and gave " . @$found . " of them.") if $list->{total_count} != @$found;

  my (@passed, @running, @failed);
  for my $listed (@$found) {
    my $id = ref $listed eq "HASH" ? $listed->{id} // "" : "";
    stop(2, "GitHub lists a run without an id for the commit $commit.") unless $id =~ /^[0-9]+$/;
    my $run = asked("repos/$repository/actions/runs/$id");
    my %is = map { $_ => ref $run->{$_} ? "" : $run->{$_} // "" } qw(id event head_branch head_sha path status conclusion run_attempt);
    my @from = map { ref $run->{$_} eq "HASH" ? $run->{$_}{full_name} // "" : "" } qw(repository head_repository);
    next unless $is{id} eq $id && $is{event} eq "push" && $is{head_branch} eq $branch && $is{head_sha} eq $commit
      && $is{path} eq $workflow && $from[0] eq $repository && $from[1] eq $repository;
    my $where = "https://github.com/$repository/actions/runs/$id (attempt $is{run_attempt})";
    if ($is{status} ne "completed") { push @running, $where }
    elsif ($is{conclusion} eq "success") { push @passed, $where }
    else { push @failed, "$where ended with \x27$is{conclusion}\x27" }
  }

  stop(1, "The CI run of $branch for the commit $commit did not succeed: " . join(", ", @failed) . ". "
    . "Read its log. If the cause was outside the repository, such as a download, run its failed jobs again, and when it is green, the failed job here. "
    . "Otherwise delete the tag, fix $branch through a pull request, and tag the new commit when its run is green.") if @failed;
  stop(1, "The CI run of $branch for the commit $commit has not ended: " . join(", ", @running) . ". "
    . "Wait until it is green, and then run the failed job here again. The tag can stay.") if @running;
  stop(1, "There is no CI run of $branch for the commit $commit. The run of a pull request and one started by hand do not count: they leave tests out. "
    . "If the commit has only just come to $branch, wait for its run, and when it is green, run the failed job here again. "
    . "Otherwise delete the tag, and tag a commit of $branch whose run is green.") unless @passed;
  print "The full CI run of $branch succeeded for the commit $commit: " . join(", ", @passed) . "\n";
' "$@"
