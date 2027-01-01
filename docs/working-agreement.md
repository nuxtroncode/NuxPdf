# Working agreement

How work on NuxPdf is planned, done and merged. It applies to people and to AI agents alike.
[CONTRIBUTING.md](../CONTRIBUTING.md) covers the licence, the sign-off and the clean-room rule;
this file covers the day-to-day process.

## Tickets

- Work is tracked in the Jira project `NUXPDF`. An epic holds tasks, and "Blocks" links give the
  order: a task is started only when every task that blocks it is Done.
- When work starts, the ticket moves to In Progress.
- At each logical unit of work, a comment on the ticket says what changed and how it was checked.
- Each ticket's description ends with a "Done when" list. The ticket moves to Done when that list
  is met and, where the work is in a repository, its pull request is merged.
- A question for the maintainer goes on the ticket as a comment. The work then moves on to the next
  unblocked ticket instead of waiting.
- The label `needs-joel` marks a step that only the maintainer can take (see below).
- The label `before-release` marks a ticket that has to be done before the next release (see "Review
  findings").

## One ticket, one branch, one pull request

- Branch name: `<prefix>/NUXPDF-123-short-description`. The prefix is a short name of
  the person whose work it is.
- Commit messages and the pull request title start with the ticket key: `NUXPDF-123: ...`. Somebody from
  outside, who has no access to Jira, names the GitHub issue in the pull request instead, and any branch
  name will do.
- Commits are signed off (`git commit -s`), as CONTRIBUTING.md requires.
- A pull request does one ticket's work. Something found on the way that is not part of the ticket
  becomes its own ticket.
- A pull request stays under about 1,500 changed lines, tests included. A ticket that needs more is
  split into tickets that each merge on their own.

## Before asking for review

- **Design check.** Where a ticket holds a choice that is hard to undo (how a file is replaced on
  disk, a limit, a file-format detail, a behaviour developers will rely on), the plan is written on
  the ticket first, and someone who did not write it tries to break it before any code is written.
- **The author runs the reviewer's checks.** Hostile and damaged input. Two threads or two programs
  at once. Memory and time on large input. Output compared byte for byte with `main` wherever
  nothing should change. Deliberate breaks in the new code, to see that a test notices each one.

## Done means

1. **Tests.** Every feature and every fix has unit tests. A bug fix starts with a test that fails
   before the fix and passes after it.
2. **CI is green on both systems.** The pull request's run builds, runs the tests and generates the
   samples on Linux and on Windows; "CI" below has the rules.
3. **Independent checks pass.** Generated PDFs are checked by tools other than NuxPdf: `qpdf`,
   veraPDF and Apache PDFBox in CI (see "Validators in CI" in CONTRIBUTING.md); qpdf also checks the
   PDFs the tests generate on Linux, and a warning of qpdf fails the run as an error does. A change must not
   make a validator result worse. A change to how pages look is also opened in a viewer, as
   CONTRIBUTING.md asks.
4. **Independent review.** Someone who did not write the change, a person or a separate agent that
   has not seen the author's reasoning, reviews the diff and runs the change: the whole test suite,
   in a clean copy, on the development machine. Each finding is fixed or becomes a ticket, as
   "Review findings" says.
5. **Documentation matches.** README, docs and samples are updated in the same pull request when
   behaviour or public names change.

## Review findings

A pull request has to be right about what it changes. It does not have to fix everything near it.

Fixed before the merge:

- anything the change introduces or makes worse;
- anything that loses or leaks data, whether or not the change caused it;
- a claim in the pull request, its tests or its documentation that is not true;
- anything that takes a few minutes to fix.

Everything else the reviewer finds becomes a ticket of its own: a defect that was already in `main`,
or an improvement the change does not depend on. For each of these:

- The comment on the reviewed ticket links to the new one.
- The new ticket gets the label `before-release` when the defect loses or exposes data, crashes, or
  affects ordinary documents. A small defect that takes an unusual file or call to meet goes without
  the label and can wait until after the release. The README lists the ones that matter to users.
- Where the finding is a defect, the same pull request adds a test for it that is marked as a known
  defect (`KnownDefect` in the tests). The test shows in every run while the defect exists, and it
  fails once the defect is fixed, so that the mark is taken off.
- The ticket that publishes a release stays blocked while any `before-release` ticket is open.

So a defect that a change did not cause does not hold up the change, and a small, rare one does not
hold up the release.

## Merging

- Every change to `main` goes through a pull request, the maintainers' own too.
- A pull request is merged when everything under "Done means" holds and a maintainer has agreed to it.
  Nothing is merged while a check is red or still running.
- The maintainers are the people named in [.github/CODEOWNERS](../.github/CODEOWNERS), and nobody else
  approves. Both are asked to review a pull request, and the approval of one is enough. A maintainer
  merges their own pull request without waiting for the other.
- Merges are squash merges, so `main` has one commit per ticket. The squash commit message keeps
  the `Signed-off-by:` line.
- Once "Protect `main`" in [releasing.md](releasing.md) is done, which takes a public repository, GitHub
  enforces the pull request, the approval and "All checks". The rest is this agreement.

## CI

**The development machine is the computer you work on.**

- **A pull request and a merge each run on Linux and on Windows,** by themselves. These are
  clean machines that nobody set up by hand, and Linux is the place where the independent checkers run.
- **A release runs no tests again.** The run of the merge has run all of them in full on the same commit. The
  Release workflow asks for that run first and stops if it did not succeed; then it makes and checks the packages
  ([releasing.md](releasing.md), step 2).
- **A program is compiled with Native AOT and run,** on Linux, once for each .NET (`tools/AotCheck`): for a pull request
  and a merge.
- **The work of a run is divided over jobs that run side by side,** so that it takes minutes and not
  half an hour. Four parts of the tests, `random`, `files`, `guide` and `rest`, run on each system,
  and the samples, the validators, the packages and the release tools in a job of their own, `packages`, on
  Linux. Each job builds for itself.
  - **NuxPdf has a build for .NET 10 and one for .NET 11, and both are tested.** Every run takes all parts with the build for
    .NET 10. With the build for .NET 11, a pull request takes `guide` and `rest` on Linux, the parts with most of the test classes, in two
    more jobs beside the others, so that nobody waits longer. A merge takes all parts on both systems, and a run
    started by hand all parts on Windows. Both builds come from the same code: what can differ is .NET.
  - **"All checks" is the one to look at.** It is green when every job of its run is, on both systems,
    and only then: a job that was skipped or cancelled has
    not passed.
  - **Every test is in exactly one part.** `rest` is every class the other parts do not name, so a new
    class is in it by itself. Each job first compares the parts with xUnit's own list of the tests
    (`tools/TestParts`), and fails when a test is in no part or in two, when a part has no tests, or
    when a class that a part names is gone. When one part has become much longer than the others,
    classes are moved in `tools/TestParts/Parts.cs`. A fifth part would not help: the run of a merge is 19 jobs side by
    side, and GitHub runs 20 at once. A class that reads barcodes back belongs in `guide`, which has the programs for it.
- **A test that is only too slow is a warning on GitHub.** Its machines are slow and shared, so a
  time measured there says little. A check of a time calls `TestSupport.InTime`; when that fails on
  GitHub, the check stays green and shows a warning with the name of the test and the times. Every
  other failure is a failure, in the same tests too: a wrong result, too much memory, a crash, a run
  that hangs. A release rests on such a run, so look at its warnings before you tag.
  - **The development machine decides about speed.** There a test that is too slow fails, and nothing
    is merged or released before the full suite is green there.
  - **Somebody looks at a warning before the next group of merges,** by running the test on the
    development machine. If it is slow there too, it is a defect like any other.
- **A pull request is opened, or pushed to, when the review is done** and the full suite is green on the
  development machine, with both builds. Its run starts by itself, and GitHub merges nothing before "All checks" is green.
  A warning that a test was too slow does not hold up the merge; it is looked at before the next group
  of merges.
- **The run counts only for what is merged.** The branch holds the latest `main` when the run starts. If
  `main` moves before the merge, it is merged into the branch, and the run starts again.
- **A pull request from a fork** runs only after a maintainer has read the change and approved the run.
- **The tests that lay out random documents run in part before a merge.** They take about four
  fifths of the suite's time, and what they check does not depend on the system. A pull request's run
  lays out an eighth of the documents (`NUXPDF_QUICK_RUN`, see
  `tests/NuxPdf.Tests/LongRun.cs`). All of them are laid out on the development machine before each
  merge, and on both systems after it. `gh workflow run ci.yml --ref <branch>
  -f full=true` lays out all of them on Windows before a merge, for a change that needs it. That run is
  on Windows alone, and its last job is called "All checks on Windows".
- **Nothing is merged while the last finished run on `main` is red.** It is fixed first.
- **A branch is pushed when a round of work is finished** and the whole suite is green on the
  author's machine, never to see what CI says. A newer push cancels the run of the older one.
- **A failed job is read, not run again.** A job is started again only when the failure was not
  the change's: the machine, the network, a download.

## Steps only the maintainer takes

- Signing in to NuGet, setting up publishing, and approving a publish. [releasing.md](releasing.md)
  says how a release is made and what has to be set up first.
- Making a repository public.
- Anything that touches the licence, the copyright line or the contribution terms. CONTRIBUTING.md
  says these are not meant to change.
- Sign-off on the names of public classes, methods and properties before a release.
- Approving a third-party tool before it is added (see "Dependencies").
- Secrets, DNS, purchases and new accounts.

Everything else is prepared up to the point where one approval finishes it.

## Dependencies

- The core package depends on nothing outside this repository. Its one dependency is
  `NuxPdf.Fonts`, the built-in font files, which is built and released with it. Keep it that way.
- `NuxPdf.Signing` depends on `NuxPdf` in exactly its own version and on one package of Microsoft's,
  `System.Security.Cryptography.Pkcs` (MIT), which the maintainer approved on 12 December 2026 for this package alone.
  When Microsoft publishes a security notice about it, the version here goes up and a release follows.
- `NuxPdf.Hyphenation` depends on `NuxPdf` in exactly its own version and on nothing else. A language is added only when the licence at the top of its
  file allows it, and with its notice.
- `NuxPdf.Fonts.Georgian`, `NuxPdf.Fonts.Armenian` and `NuxPdf.Fonts.Amharic` each depend on `NuxPdf` in exactly their own version and on nothing else. The maintainer approved
  their six font files, two in each, on 30 December 2026. Another font, or a newer version of one, is added only after such an approval.
- NuxPdf never depends on a hobby project. Where an optional package needs a dependency, it comes
  from a major company or another established software provider.
- Anything bundled with NuxPdf, such as fonts, must be free to use forever and free to redistribute
  inside NuxPdf. Its licence text ships with it.
- Functionality that exists elsewhere is studied from specifications and written here from first
  principles, under the clean-room rule in CONTRIBUTING.md.
- A third-party tool is added to the build, the tests or CI only after the maintainer has approved
  it: a package, a program or a GitHub action. He is told its name, who makes it, its licence and
  what it is for, and decides each one. A free, open-source development tool that NuxPdf does not
  depend on is the kind that can be approved. Work that does not need the tool carries on while
  the answer is open.

## Claims

Every claim in the README and the documentation must be reproducible from this repository: a test,
a CI job or a tool that is checked in. A claim that cannot be reproduced is removed.
