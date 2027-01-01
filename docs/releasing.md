# Releasing

How a version of NuxPdf is released, for a maintainer who has not done it before.

A release is seven packages with one version: `NuxPdf`, `NuxPdf.Fonts`, which `NuxPdf` asks for
in exactly that version, and `NuxPdf.Signing`, `NuxPdf.Hyphenation`, `NuxPdf.Fonts.Georgian`, `NuxPdf.Fonts.Armenian` and `NuxPdf.Fonts.Amharic`, which ask for exactly that
`NuxPdf`. They are always built, checked and published together. [tools/packages.txt](../tools/packages.txt) names them, in the order in which they are
published: the workflows read it. A new package is added there, in [tools/PackageCheck](../tools/PackageCheck/Program.cs), and as a push step in
`publish.yml`; a test compares that step with the list.

A release has five steps, and only the second runs by itself. The sections below have the same
numbers.

1. You push a git tag such as `v1.2.3`, on a commit that `main` itself was at.
2. The **Release** workflow builds, tests and packs that version and makes a **draft** release on
   GitHub that holds the packages. Nothing has left GitHub at this point.
3. You check the draft release.
4. You start the **Publish to NuGet** workflow by hand. A named person approves it, and it sends
   the packages the Release workflow built to nuget.org.
5. You publish the draft release on GitHub.

**Publishing to NuGet is set up and switched on** since the first release, `0.1.0-preview.1`, on
25 December 2026. "What the owner sets up once" says how. Signing in to NuGet, setting up publishing
and approving a publish are steps only a maintainer takes ([working agreement](working-agreement.md)).

## Versions

The tag is the version. Nothing else in the repository holds it.

| Tag | Version of all packages |
| --- | --- |
| `v1.2.3` | `1.2.3` |
| `v1.2.3-preview.4` | `1.2.3-preview.4` |
| no tag: your machine, CI on a branch or on `main` | `0.0.0-dev` |

- A release tag is the letter `v` and a version: three numbers with dots between them and, for a
  pre-release, a hyphen and a label. A number has no leading zero and is at most 65534, which is
  what an assembly's version can hold. A label is lowercase letters, digits and hyphens in parts
  with dots between them. The whole version has at most 64 characters, which is what nuget.org
  takes. A build suffix (`+abc`) is not accepted. The rule is
  [tools/release-version.sh](../tools/release-version.sh), and CI tests it.
- The label is lowercase because NuGet takes `1.0.0-PREVIEW.1` and `1.0.0-preview.1` for one
  version. With one spelling, one version has one tag.
- A build without a tag is `0.0.0-dev`. No release starts with `0.0.0`: every tag `v0.0.0` or
  `v0.0.0-...` is refused. So `0.0.0-dev` is lower than every release, a package manager never
  prefers it to one, and a package with that version did not come from a release.
- The workflow passes the version to `dotnet` as `-p:Version=...`. To build a version by hand,
  do the same: `dotnet pack src/NuxPdf -c Release -p:Version=1.2.3`. That takes the .NET 11 SDK: the package holds a build
  for .NET 10 and one for .NET 11, and the .NET 10 SDK stops with a message.
- In the package, `NuxPdf` names its dependency as `[1.2.3]`: it asks for that version of
  `NuxPdf.Fonts` and no other. A plain `1.2.3` would ask for "1.2.3 or later".
  [src/NuxPdf/NuxPdf.csproj](../src/NuxPdf/NuxPdf.csproj) makes the dependency exact, and
  [tools/check-packages.sh](../tools/check-packages.sh) fails the build if it is not.
  `NuxPdf.Signing`, `NuxPdf.Hyphenation`, `NuxPdf.Fonts.Georgian`, `NuxPdf.Fonts.Armenian` and `NuxPdf.Fonts.Amharic` name `NuxPdf` in the same way. `NuxPdf.Signing` also asks for Microsoft's `System.Security.Cryptography.Pkcs`, in the version
  that [its project](../src/NuxPdf.Signing/NuxPdf.Signing.csproj) names or a later one. The check
  refuses anything below 10.0.13, because of the faults known when this was written. That number stands in
  [tools/PackageCheck/Program.cs](../tools/PackageCheck/Program.cs) and learns of no new fault by itself: when Microsoft
  publishes one, raise it there and in the project.
- **NuGet warns about another version; it does not refuse it.** A project that installs only
  `NuxPdf` gets the right `NuxPdf.Fonts`. A project that also names `NuxPdf.Fonts` itself, in
  another version, gets that one: with `NuxPdf` 1.2.3 and `NuxPdf.Fonts` 1.2.4, the restore gives
  the warning NU1608 ("NuxPdf 1.2.3 requires NuxPdf.Fonts (= 1.2.3) but version NuxPdf.Fonts 1.2.4
  was resolved"), takes 1.2.4, and the build goes through. The program can then fail when it
  runs: `NuxPdf` reads the fonts through a class that `NuxPdf.Fonts` keeps internal, and that
  class is only sure to be what `NuxPdf` expects in the version it was built with. Nothing in
  `NuxPdf` checks the version of the fonts when it runs, so such a failure does not name the
  cause. `NuxPdf.Signing`, `NuxPdf.Hyphenation`, `NuxPdf.Fonts.Georgian`, `NuxPdf.Fonts.Armenian` and `NuxPdf.Fonts.Amharic` depend on `NuxPdf` in the same way, and a project that names another `NuxPdf` gets the same warning.
  `PdfSigner` compares the two versions when it is made, and `LanguagePatterns.For` when it is called, and the exception names both.

Choosing the version:

- Follow [Semantic Versioning](https://semver.org): the first number for a change that breaks
  code written against the last release, the second for new features, the third for fixes. From
  the release candidate `1.0.0-rc.1` to `1.0.0` only faults are cured, and the names marked `[Obsolete]` go in `1.0.0`. The README says what may change after that.
- Number pre-releases after a dot: `1.0.0-preview.9` comes before `1.0.0-preview.10`, but
  `preview9` would come after `preview10`.
- A version is used once. nuget.org never lets a version be replaced or used again, even when it
  was published by mistake.
- To try the workflow out without releasing, use a version nobody will take for a release, such
  as `v0.0.1-test.1`, and delete the tag and the draft release afterwards. Never publish such a
  version to NuGet.

## Before you tag

- The commit you release is one that `main` itself was at, and CI is green on it: the commit a
  pull request became when it was merged, not a commit from inside the pull request. The Release
  workflow refuses a tag on any other commit; step 2 says how it tells.
- CI on `main` runs every test in full, on Linux and on Windows, and the release does not run them again. So wait until
  that run is green before you tag: the Release workflow refuses a commit whose run is missing, still going or failed. Look at
  its warnings too: a test that was only too slow is one, and the full suite on the development machine (the computer you
  work on) fails for it.
- The names of public classes, methods and properties have the maintainer's sign-off, as the
  working agreement asks before a release.
- The README is right for this version, its status line and "Known limits" above all. It is packed in the
  package, and nuget.org shows it: a mistake found later stays there until the next version.
- A fresh AI agent has done the set tasks with this version's package and its guide alone, and each
  failure became a fix or a ticket: [tools/AgentTrial](../tools/AgentTrial/README.md) says how.
- The lists that others keep are still the ones we have. Compare them, and update ours where they changed:
  - The numbers of GS1, which stand in brackets in its codes: [Gs1Text.cs](../src/NuxPdf/Barcodes/Gs1Text.cs) against https://ref.gs1.org/ai/ and
    the current GS1 General Specifications. A new edition usually comes each January. `EveryIdentifierTakesWhatFitsAndNothingElse` in
    [Gs1Tests.cs](../tests/NuxPdf.Tests/Gs1Tests.cs) counts them and tries each, but does not see
    that GS1 changed something. The comment and the messages in `Gs1Text.cs`, `Gs1Tests.cs` and the page
    [Barcodes and QR codes](guide/barcodes.md) name the edition we follow: change it there too. Copy no text of GS1's.
  - The countries of SEPA, whose accounts a SEPA code takes, and how long an account number (IBAN) is in each: `SepaLengths` in
    [PaymentCode.cs](../src/NuxPdf/Payments/PaymentCode.cs) against the list of the European Payments Council (EPC171) and the IBAN Registry of SWIFT.
    `AnIbanHasTheLengthOfItsCountryAndTheCountryIsInSepa` in [PaymentCodeTests.cs](../tests/NuxPdf.Tests/PaymentCodeTests.cs) has the same
    list and has to change with it. The comment in `PaymentCode.cs` and the page [Payment codes on invoices](guide/payment-codes.md) name the editions or the date.

## 1. Tag the commit

    git fetch origin
    git tag -a v1.2.3 -m "NuxPdf 1.2.3" <the commit>
    git push origin refs/tags/v1.2.3

The push names the tag in full, so that it is the tag and nothing else of that name that goes
up. Push one tag at a time. GitHub starts no workflow when more than three tags are pushed at
once.

## 2. What the Release workflow does

The push starts [release.yml](../.github/workflows/release.yml). Watch it under Actions, or with
`gh run watch`. It does this, one after the other:

1. **Version from the tag.** Its first step turns the tag into the version. A tag that is not a
   version fails here, with a message that says what a release tag looks like. Then it fetches
   the whole history and asks whether `main` itself was at the tagged commit
   ([tools/commit-on-branch.sh](../tools/commit-on-branch.sh)), and fails if it was not. Nothing
   has been built at that point.

   "In the history of `main`" would not be enough. A pull request that is merged with a merge
   commit brings its own commits into that history, and `main` was never at one of them: nobody
   reviewed or tested the repository as it was in the middle of the pull request. What `main` was
   at is its *first-parent line*: from its newest commit back through the first parent of each
   commit. Every merge commit and every squashed pull request is on it; the commits a merge
   brought in are not. `git log --first-parent origin/main` lists it.

   One case the rule cannot tell: a pull request merged by *rebasing* puts each of its commits on
   that line, the ones in the middle too. That is why "What the owner sets up once" asks for
   squash merging only: then every commit on the line is a state that was reviewed.

   Nothing that is merely named like `main` can stand in for it. git looks a short name up among
   the tags before the branches, so a tag that someone named `origin/main` would be taken for the
   branch, and a tag can be put on any commit. The workflows therefore ask for the branch by the
   full name of its ref, `refs/remotes/origin/main`, for the tag by `refs/tags/v1.2.3`, and for
   the commit by its full id, and each is read as exactly that or not at all.
2. **Main's CI run.** It asks GitHub whether the CI run of `main` succeeded for exactly the tagged commit
   ([tools/ci-passed.sh](../tools/ci-passed.sh)). That run took every test in full, on Linux and on Windows, with the build for
   .NET 10 and with the one for .NET 11, so the tests are not run a second time. Only the run that the push to `main` started
   counts, of this repository's own [ci.yml](../.github/workflows/ci.yml): the run of a pull request is shorter, and one started by hand is on
   Windows alone. When it was run again, its latest attempt counts. If there is no such run, if it has not ended or did not
   succeed, or if GitHub does not answer, the release stops here with a message that says what to do, and nothing has been built.
3. **Build and pack.** This is the CI workflow itself, [ci.yml](../.github/workflows/ci.yml),
   called with the version, which makes it run its job for the packages and no other: the same build, samples, validators and checks of the
   packages as on every pull request. Without a green "All checks" there is no draft. The job
   `packages (ubuntu-latest)` packs the seven packages with their symbols packages
   (`.snupkg`) and checks them with [tools/check-packages.sh](../tools/check-packages.sh): each
   of the fourteen files holds the files of its kind and no other, says about itself what it should
   and nothing more, and every assembly, symbols file, readme, guide page and licence text in it
   is, byte for byte, the file the build made or the repository holds. It then installs the
   package into a new project with
   [tools/test-installed-package.sh](../tools/test-installed-package.sh): nothing is copied into
   the project, the guide is where [its page for AI assistants](guide/ai-assistants.md) says, and
   the programs of that page build and run. It does so once for .NET 10 and once for .NET 11, and each project has to take the
   build that is meant for it. [tools/test-installed-signing.sh](../tools/test-installed-signing.sh) does the same
   with `NuxPdf.Signing`, and signs a document twice, and
   [tools/test-installed-hyphenation.sh](../tools/test-installed-hyphenation.sh) with `NuxPdf.Hyphenation`, and divides words, and
   [tools/test-installed-languages.sh](../tools/test-installed-languages.sh) with `NuxPdf.Fonts.Georgian`, `NuxPdf.Fonts.Armenian` and `NuxPdf.Fonts.Amharic`, each alone and all together, and writes their languages. The job keeps the fourteen files on the run, as the artifact
   `nuget-package`. It also writes, for each package, the list of what is inside it
   (an SBOM, SPDX 2.3) with [tools/sbom.py](../tools/sbom.py), and keeps the seven lists as the artifact `sbom`.
   And it puts the PDFs that the samples of the guide make into one file, `NuxPdf.1.2.3.examples.zip`, for the website: the artifact `examples`. Nothing is packed a second time. The run of `main` tested
   builds of the same commit; they differ from these only in the version, which was `0.0.0-dev` there.
   Then the job **Sign what was built** makes GitHub's build provenance for the fourteen files, the seven lists and the PDFs of the samples
   ([actions/attest](https://github.com/actions/attest)): a signed statement that this workflow, on this tag and commit,
   made files with these checksums. It runs no file of the repository.
4. **Draft release.** It takes the fourteen files and the seven lists from the run and checks them against the tag once
   more: each file holds the package its name says, in the tag's version; `NuxPdf` depends on
   exactly that version of `NuxPdf.Fonts`, and `NuxPdf.Signing`, `NuxPdf.Hyphenation`, `NuxPdf.Fonts.Georgian`, `NuxPdf.Fonts.Armenian` and `NuxPdf.Fonts.Amharic` on that of `NuxPdf`; the symbols packages are there; and each package
   records the tagged commit, with source links that lead to the files of that commit. This job
   has the packages and not the build, so it does not compare their files with it again. Then it
   makes a draft release for the tag. The draft holds the fourteen files, the seven lists, the build provenance and the PDFs of the samples, and its notes list the
   commits since the release before this one: the nearest release tag on an earlier commit. A
   version with a label is marked as a pre-release. If any release, draft or not, has the tag's
   name already, the job stops and changes nothing.

**GitHub keeps the artifact `nuget-package` for 90 days**, which is its own default and what this
repository has. Step 4 publishes those files and no others, so a version is published within 90
days of its tag. "When a step fails" says what to do after that.

Two builds of one tag give the same bytes for every file inside the packages. The package files
themselves still differ, because a package records the time at which each file was packed. So a
release is built once, and step 4 publishes what that one run built.

A name with an `@` before it in a commit's subject would notify that person when the release is
published. The notes are written so that it does not:
[tools/release-notes.sh](../tools/release-notes.sh) puts a character that takes no space after
every `@`.

## 3. Check the draft release

Open Releases on GitHub. Only people who can write to the repository see a draft.

- It holds twenty-three files: the build provenance `NuxPdf.1.2.3.intoto.jsonl`, the PDFs of the guide's samples `NuxPdf.1.2.3.examples.zip`, `NuxPdf.1.2.3.nupkg`, `NuxPdf.Fonts.1.2.3.nupkg`, `NuxPdf.Signing.1.2.3.nupkg`, `NuxPdf.Hyphenation.1.2.3.nupkg`,
  `NuxPdf.Fonts.Georgian.1.2.3.nupkg`, `NuxPdf.Fonts.Armenian.1.2.3.nupkg`, `NuxPdf.Fonts.Amharic.1.2.3.nupkg`, and beside each the same name with `.snupkg` and with `.spdx.json`. **Leave the files as they are.** Step 4 compares them with
  what the run built, byte for byte, and publishes nothing if one was replaced, added or taken
  away.
- Its notes name the commit you tagged and link to the run that built it. Rewrite the notes for
  people who use the library: the commit list is a start, not the text to publish.
- To try the packages before anyone else can, download them and use the folder as a package
  source:

      gh release download v1.2.3 --dir try --pattern "*.nupkg"
      dotnet new console -o TryNuxPdf
      dotnet add TryNuxPdf package NuxPdf --version 1.2.3 --source "$PWD/try"

## 4. Publish to NuGet

Start [publish.yml](../.github/workflows/publish.yml) from `main`: under Actions, choose
"Publish to NuGet", then "Run workflow", leave the branch on `main`, and type the tag. Or:

    gh workflow run publish.yml --ref refs/heads/main -f tag=v1.2.3

A tag whose run made no lists of what is inside, one from before the workflows made them, is not published by this
workflow: tag again with the next version.

Merge nothing that changes what a package may hold, such as a new guide page, between the tag and
this step: the check of the packages here is the one on `main`, not the one at the tag, and it would
refuse the packages.

The command names the branch in full, so that it is the branch `main` and not a tag someone
named `main`. The workflow's first step refuses a run that was started from anything else.

It builds nothing. Its first job, **Fetch and check the packages**, does this, in this order, and
stops at the first thing that is not so:

1. The run was started from `main`.
2. The tag is a version, by the same rule as in the Release workflow.
3. The tag exists, and `main` itself was at the commit it names: the rule of step 2, asked of the
   whole history again.
4. The Release workflow has exactly one run that succeeded for this tag on this commit, and
   GitHub still keeps that run's packages. The job takes all the files of a release from that run.
5. There is exactly one release with the tag's name, and it holds the same twenty-three files, byte for
   byte, and no other file. So what you looked at in step 3 is what is published.
6. The packages pass [tools/check-packages.sh](../tools/check-packages.sh) for the tag's version
   and commit: each holds the files of its kind and no other, and says about itself what it
   should and nothing more. The run's summary lists them with their SHA-256.
7. Once publishing is switched on: the environment `nuget` exists and has a required reviewer,
   no bypass for administrators, and `main` as the only branch that may deploy
   ([tools/check-environment.sh](../tools/check-environment.sh)).

Why the packages come from the run: this job has the packages and not the build. The check
refuses a package that holds a file too many or says something it should not, but a file inside
a package that was replaced by another of the same name looks the same to it; only the build can
tell the two apart, and CI compares them there. A person who can write to the repository can
also put files on a draft release or make a draft by hand. So a file is known to be the one that
was checked only when it comes from the run that built it.

The second job, **Publish**, waits until the reviewer of the `nuget` environment approves it. On
the run's page, the reviewer chooses "Review deployments". The summary of the first job shows
what is about to be published. After approval the job:

1. takes the fourteen files from the first job;
2. asks nuget.org which of the seven packages it already has in this version
   ([tools/publish-plan.sh](../tools/publish-plan.sh)). This needs no key. With none there,
   all are pushed. With some there, only the others are pushed. With all there, the job fails:
   the version is published, and a version on nuget.org is never replaced;
3. signs in to nuget.org;
4. pushes `NuxPdf.Fonts`, then `NuxPdf`, then `NuxPdf.Signing`, then `NuxPdf.Hyphenation`, then `NuxPdf.Fonts.Georgian`, `NuxPdf.Fonts.Armenian` and `NuxPdf.Fonts.Amharic`, each with its symbols package. A push of a version
   that is there already fails; nothing is passed over in silence.

The summary of the Publish job says what was on nuget.org already and what this run pushed.

**Nothing is checked again between the first job and the approval**, however long the approval
takes. That is safe, because nothing is fetched again either. The first job keeps the fourteen files
it took from the Release workflow's run and checked, as an artifact of this run, and the Publish
job pushes those: nothing outside the run can put other files in their place. A draft release
that is changed after the check, a tag that is moved, a branch that is pushed: none of them
changes what is pushed. If the artifact is deleted, the Publish job finds nothing and fails. The
one thing that is asked after the approval is what can change outside GitHub: what nuget.org
already has.

nuget.org validates a package before it lists it. Microsoft's page on symbols packages says that
this usually takes under 15 minutes. Wait until
`https://www.nuget.org/packages/NuxPdf/1.2.3`,
`https://www.nuget.org/packages/NuxPdf.Fonts/1.2.3`,
`https://www.nuget.org/packages/NuxPdf.Signing/1.2.3`,
`https://www.nuget.org/packages/NuxPdf.Hyphenation/1.2.3`,
`https://www.nuget.org/packages/NuxPdf.Fonts.Georgian/1.2.3`,
`https://www.nuget.org/packages/NuxPdf.Fonts.Armenian/1.2.3` and
`https://www.nuget.org/packages/NuxPdf.Fonts.Amharic/1.2.3` all show the version.

While publishing is switched off, the run ends in one of two ways, and nothing is published
either way:

- The job "Publishing is switched off" fails, and "Publish" is skipped: the repository variable
  is not set.
- "Publish" fails at "Sign in to NuGet": the variable is set, and nuget.org has no policy yet that
  lets this workflow sign in.

**Once, for 1.0.0, when the new versions show:** mark `NuxPdf.Fonts.MoreLanguages` as deprecated. It was published with the previews and 1.0.0-rc.1, and the packages for
Georgian, Armenian and Amharic take its place. On nuget.org: your account name, "Manage packages", "Published packages", the "Manage package" icon of that
package, the "Deprecation" section. Choose all its versions and the reason that it is legacy and no longer maintained. The form has room for one alternate package: give
`NuxPdf.Fonts.Georgian`, and name all three in the message: "Use NuxPdf.Fonts.Georgian, NuxPdf.Fonts.Armenian and NuxPdf.Fonts.Amharic in its place." It is not unlisted or
deleted, so programs that use it still restore it.

The sign-in and the pushes of `NuxPdf.Fonts` and `NuxPdf`, symbols packages included, worked in the first release. Read the log of
every push step to the end all the same: each has to say that the symbols package was pushed.

## 5. Publish the GitHub release

When all seven packages are on nuget.org, open the draft and choose "Publish release", or:

    gh release edit v1.2.3 --draft=false

The README and the guide need no change after this. They are inside the package, so they were right
before the tag, and a test refuses a page that says the package cannot be installed yet.

The README links to pages of https://www.nuxpdf.com. A guide page that is new in this version is not
there until the website shows this version, and its link on nuget.org leads nowhere until then. The
website takes the guide out of the package on nuget.org by itself, within a day. To have it at once,
start the workflow "Azure Static Web Apps CI/CD" of the website's repository by hand on `main`. Do that after this
step and not before: the website takes the PDFs beside the samples from the GitHub release, which nobody can read while it
is a draft. A website built too early has no links to them until the workflow is started by hand again.

## When a step fails

Read the log of the step that failed first. Do not run a job again to get a pass; run it again
only when the cause was outside the repository, such as a download that failed. Then choose
"Re-run failed jobs", not "Re-run all jobs": a run that built twice holds only its newest
packages, and a draft made from the first build no longer matches them.

**Nothing is public until step 4.** Before that, a release can be taken back completely: delete
the draft release, delete the tag, fix the cause on `main` through a pull request, and tag again.
The same version can be used, because it never left the repository.

    gh release delete v1.2.3 --yes
    git push origin :refs/tags/v1.2.3
    git tag -d v1.2.3

Do not add `--cleanup-tag` to the first command unless you mean to delete the tag as well. When
several drafts carry the tag's name, the first command deletes one of them; run it until
`gh release list` shows none.

Tagging the same commit with the same tag a second time gives the Release workflow a second run
for it. If the first one succeeded, step 4 then finds two and refuses. Delete the run that is not
to count (`gh run delete <run id>`), or use the next version number.

| What you see | What it means and what to do |
| --- | --- |
| "The tag must be a version" fails | The tag is not `v` and a version; the message says which rule it breaks. Delete the tag and push a correct one. |
| "The tagged commit must be on main" fails | `main` itself was never at the tagged commit; the message says which of two cases it is. Either the commit is not in the history of `main` at all: it is on another branch. Or it is in that history and came in with a merge: it is a commit from inside a pull request, and the commit to tag is the one the pull request became on `main`. Delete the tag and tag a commit that `git log --first-parent origin/main` lists. Do delete it: once its commit is merged, a tag left behind is taken for the release before in the notes of the next one. |
| "Every test must have passed on main" fails | The full CI run of `main` for the tagged commit is not known to have succeeded; the message says which case it is. **Still running:** wait until it is green, then choose "Re-run failed jobs" on the release run. The tag can stay. **Failed:** read its log. After a cause outside the repository, run its failed jobs again, and when it is green, those of the release run. Otherwise take the release back as above, fix `main`, and tag the new commit when its run is green. **No run:** if the commit has only just been merged, wait for its run. Otherwise take the release back and tag a commit of `main` whose run is green; a run started by hand does not count. **No answer from GitHub:** run the failed job again later. |
| "Build and pack" fails | The packages could not be built or do not pass a check, or a validator or download failed. Take the release back as above, fix `main`, tag again. |
| "Check the packages" or "Check the packages against the tag" fails | The message names the mistake: an id, a version, the dependency, a file or an element that does not belong in a package, a file that is not the one the build made, a missing symbols package or the commit. It is a fault in the build files or the workflow. Take the release back, fix it, tag again. When a package is meant to hold something new, such as one more file, the pull request that adds it also adds it to [tools/PackageCheck/Program.cs](../tools/PackageCheck/Program.cs), which lists what each package may hold, and CI fails until it does. |
| "Find the tagged commit" fails, in the Release workflow | The tag was deleted, or moved to another commit, while the workflow ran: what was built is no longer what the tag names. Nothing was released. Take the release back as above and tag again. |
| "Make the draft release" says there is a release already | An earlier run for this tag left its draft behind, or someone made a release with that name. Delete it with the first command above, then run the failed job again. If the release is not a draft, the version is released: use a new version. |
| Publish: "Publishing starts from main" fails | The run was started from another branch or from a tag. Start it again and leave the branch on `main`. |
| Publish: "Find the tagged commit" fails | The tag was mistyped and does not exist. |
| Publish: "The tagged commit must be on main" fails | `main` itself was never at the tagged commit. The Release workflow refused the tag for the same reason (the second row of this table), so there is nothing to publish: delete the tag and tag a commit `main` was at. If there is a draft release for the tag all the same, the workflow that made it was not the one on `main`. Do not publish it; find out where it came from. |
| Publish: "Find the run of the Release workflow" says there is no run | The Release workflow did not succeed for this tag on this commit. Open its run for the tag and deal with what failed there. Packages that it did not build are not published, wherever they are. |
| Publish: the same step says there is more than one run | The tag was pushed more than once on this commit. Delete the runs that are not to count with `gh run delete <run id>`, so that the one whose packages are on the draft is left; or take the release back and use the next version number. |
| Publish: the same step says the packages are no longer kept | More than 90 days have passed since the tag was built. Take the release back as above, delete the old run with `gh run delete <run id>`, and tag the commit again; or release it under the next version number. |
| Publish: "The draft release must hold the same files" says there is more than one release | GitHub lets several draft releases carry one tag name. The summary of the Release workflow's run gives the address of the one it made. Delete the others on their pages. |
| Publish: the same step says a file is not the file the run built, is missing, or does not belong | The files on the release were changed after the workflow made it. Do not publish them. Delete the release, then run the "Draft release" job of the Release workflow's run again: it makes the draft anew from what the run built. Find out who changed the files, and why. |
| Publish: "The environment must have its rules" fails | Publishing is switched on and the environment `nuget` is missing or lacks a rule; the log names each one. See "What the owner sets up once". |
| Publish: "Publishing is switched off" | The repository variable is not set. See "What the owner sets up once". |
| Publish: "Ask nuget.org what it has already" says all packages are there | This version is published. There is nothing to do; if it is wrong, see below. |
| Publish: the same step says nuget.org could not be asked | nuget.org did not answer, or not with a list of versions. Nothing was pushed. Start the workflow again later. |
| Publish stops at "Sign in to NuGet" | Nothing was pushed by this run. nuget.org refused the sign-in, or the secret `NUGET_USER` is missing: compare the trusted publishing policy with the values below, letter by letter, and see whether it has become inactive. |
| `NuxPdf.Fonts` was pushed and `NuxPdf` was not | The publish stopped half-way. `NuxPdf.Fonts` alone does no harm: nothing depends on it yet. Wait until `https://www.nuget.org/packages/NuxPdf.Fonts/1.2.3` shows the version, then start the Publish workflow again for the same tag. It finds `NuxPdf.Fonts` there, says so in its summary, and pushes only `NuxPdf`. Started too early, it tries to push `NuxPdf.Fonts` again and fails, with nothing changed; wait and start it again. |
| `NuxPdf` was pushed and `NuxPdf.Signing`, `NuxPdf.Hyphenation` or one of `NuxPdf.Fonts.Georgian`, `NuxPdf.Fonts.Armenian` and `NuxPdf.Fonts.Amharic` was not | The others work without it. If the log says that nuget.org refused the package, the trusted publishing policy may not allow a new package of this name: see step 8 of "What the owner sets up once". Then start the Publish workflow again for the same tag, as in the row above: it pushes only what is missing. |
| A package was pushed and its symbols package was not | The log of the push step says so. The workflow does not push the symbols later, because it finds the package there and leaves it. The maintainer pushes the `.snupkg` file from the release by hand, and that takes **a long-lived API key**, the one thing trusted publishing is there to avoid: the workflow's key lasted an hour and never left the run. On nuget.org: your user name, "API Keys", "Create"; under "Select Scopes" choose "Push"; under "Select Packages" the glob pattern `NuxPdf*`; the shortest expiry on offer. Then `dotnet nuget push NuxPdf.1.2.3.snupkg --api-key <the key> --source https://api.nuget.org/v3/index.json`, and delete the key on the same page at once. Do not store it anywhere. |
| A version is on nuget.org and is wrong | It cannot be deleted or replaced. See below. |

### A version on nuget.org cannot be taken back

nuget.org does not delete packages, and a version number cannot be used a second time. What you
can do:

1. **Unlist the version.** On nuget.org: your account name, "Manage packages", "Published
   packages", the "Manage package" icon, the "Listing" section, choose the version, clear "List
   in search results", save. Do it for all seven packages, `NuxPdf.Signing`, `NuxPdf.Hyphenation`, `NuxPdf.Fonts.Georgian`, `NuxPdf.Fonts.Armenian` and `NuxPdf.Fonts.Amharic` first, then `NuxPdf`. An unlisted version no longer
   appears in search, and a project that asks for exactly that version can still restore it. So can
   a project that asks for a floating version such as `1.0.0-*`, when the unlisted version is the
   newest that fits. Unlisting keeps new users away; only a fixed version helps the others.
2. **Release a fixed version** with a higher number, of all packages, by the five steps above.
3. If people should move away from the bad version, nuget.org can also mark it as deprecated;
   Microsoft's page on deleting packages, under "Sources", links to how.
4. **Say so on GitHub.** If the GitHub release is still a draft, do not publish it. If it is public,
   put a line at the top of its notes that says what is wrong and which version to take. Leave the
   tag where it is: it says what the package on nuget.org was built from.

If the package holds something private, unlisting does not hide it: anyone can still download it by
its version. Treat it as public from the moment of the push: change a password or a key at once, and
ask the NuGet team, as below, to delete the package.

The NuGet team deletes a package only in exceptional cases, such as harmful content or a
copyright violation; the "Contact support" button on the package's page reaches them.

## What the owner sets up once

All of it is done since 25 December 2026, except the mail about the name prefix in step 8. The policy also covers
`NuxPdf.Signing`, which came later: `0.1.0-preview.4` was published with it. **`NuxPdf.Hyphenation`, `NuxPdf.Fonts.Georgian`, `NuxPdf.Fonts.Armenian` and `NuxPdf.Fonts.Amharic` are
newer still:** the policy allows new packages with the pattern `NuxPdf*`, as its page on nuget.org said on 28 December 2026. Before the first publish of a
package, see in step 7 that its name is free. This is the
record, and the way to set it up again. Each item is done by hand, by the owner, **in this order**. The
order matters: from the moment nuget.org has the policy of step 8, a run of `publish.yml` in the
environment `nuget` can get a key. So the environment and the rules around it come first, the
policy after them, and the switch last.

The workflows check a good deal themselves: that `main` was at the tagged commit, that a publish
is started from `main`, that the packages come from the Release workflow's run. Those checks are
lines in workflow files, and a person who can push a branch can push a changed workflow file.
They stop mistakes. What stops intent is the settings below, which a workflow file cannot change.

### 1. The repository is public

- The packages send people to the repository: the project address on nuget.org, and the source
  links a debugger follows. While the repository is private, both lead nowhere.
- On GitHub's Free plan, which the `nuxtroncode` organization has, environments with required
  reviewers, rule sets and branch protection are for public repositories only. While the
  repository is private, GitHub answers "Upgrade to GitHub Pro or make this repository public"
  where the rules of steps 2, 5 and 6 are set. Steps 3 and 4 are settings a private repository
  has too.
- At once after it is public, under Settings, "Advanced Security", enable "Private vulnerability
  reporting". SECURITY.md and the issue forms send people to
  https://github.com/nuxtroncode/NuxPdf/security/advisories/new, and that form is there for others only
  when the setting is on.

### 2. Protect `main`

Settings, Rulesets, "New ruleset", "New branch ruleset", twice. Both target the default branch, with the
status Active.

**For everybody**, with an empty bypass list. Select at least: "Restrict deletions", "Block force
pushes", "Require a pull request before merging" with no approval, and "Require status checks to pass"
with the job a pull request runs, `All checks`, which is green only when every other job is, on Linux and
on Windows.

**For everybody but the maintainers.** Select "Require a pull request before merging" with one approval
and "Require review from Code Owners": the approval of somebody named in
[.github/CODEOWNERS](../.github/CODEOWNERS). Put the role "Repository admin" on the bypass list, for pull
requests only. The maintainers have that role and nobody else does. So they merge their own pull requests
without waiting for each other, and never past a red check, because the first rule set has no bypass.
The first pull request showed that a merge waits for the green checks, and that a maintainer can merge
without a review. A pull request by somebody else has not been tried yet.

Do not require `All checks on Windows`: that is the job of a run started by hand, and GitHub does not count
such a run for a pull request, so nothing could be merged.

With these rules, what is on `main`, and so what a release and a publish run, went through a pull request that a
maintainer merged or approved.

### 3. Merge pull requests by squashing only

Settings, General, "Pull Requests": clear "Allow merge commits" and "Allow rebase merging", and
leave "Allow squash merging" selected. GitHub allows all three until this is set.

A release is made from a commit that `main` itself was at. With squashing, a pull request becomes
one commit on `main`, the state that was reviewed, and `main` is never at anything else. With
merge commits, the commits from inside a pull request come into the history of `main` as well;
the workflows refuse a tag on one of them. With rebasing, those commits are put on `main` one
after the other, and there the workflows cannot tell them from a state that was reviewed: only
this setting keeps them out.

### 4. Workflow tokens that read, by default

Settings, Actions, General, "Workflow permissions": choose the restricted setting, read access
to the repository's contents and packages, and save. With the permissive one, read and write, a
workflow that does not say what its token may do gets a token that may write to the repository. The
three workflows here say what their tokens may do, and a job that needs to write says so itself, so
nothing changes for them. The setting is for the workflow that is added later and does not say it.

### 5. A rule set for release tags

Settings, Rulesets, "New ruleset", "New tag ruleset". Target tags that match `v*`. Set the status
to Active, and select "Restrict creations", "Restrict updates", "Restrict deletions" and "Block
force pushes". Under "Bypass list", add the people who make releases, or the role "Repository
admin". Then only they can make a release tag, and nobody can move one.

A suggestion on top of that, to weigh and not a requirement: let the rule set cover every tag,
not only `v*`. Under "Target tags", add the target that includes all tags (GitHub's API writes it
`~ALL`). The pattern `*` would not do it: a `*` in a pattern stops at a `/`, and the tag to keep
out is one like `origin/main`. The workflows no longer go by what other tags are named, so
nothing depends on this; it keeps tags that are made to be taken for a branch out of the
repository altogether. What it costs: nobody but the people on the bypass list can create, move
or delete any tag, for any purpose. This target has not been tried here.

### 6. The environment `nuget`

Settings, Environments, "New environment", name `nuget`, "Configure environment". Then:

- "Required reviewers": add yourself, and "Save protection rules". One reviewer's approval lets
  the job run. Leave "Prevent self-review" off if the person who starts a publish also approves
  it.
- Clear "Allow administrators to bypass configured protection rules", and save. It is on when an
  environment is made, and with it on an administrator can let a publish through without the
  reviewer.
- "Deployment branches and tags": "Selected branches and tags", and add one rule, of type
  Branch, for `main`. A publish started from any other branch or from a tag is then refused by
  GitHub itself, so only a workflow file that was reviewed and merged can publish.
- "Environment secrets": add `NUGET_USER` with your nuget.org user name. The page under
  "Sources" recommends a secret for it. If you have no nuget.org account yet, do the first part
  of step 7 and come back.

Make the environment here, by hand, before anything else names it. A job that names an
environment that does not exist makes it, with no rule on it, and then waits for nobody.

### 7. nuget.org: the account and the names

1. **An account.** Sign in at https://www.nuget.org with a Microsoft account. The user name you
   choose (the profile name, not the email address) is what the sign-in step sends. If the
   packages are to belong to an organization, create it on nuget.org and be a member of it.
2. **The names.** See that https://www.nuget.org/packages/NuxPdf,
   https://www.nuget.org/packages/NuxPdf.Fonts,
   https://www.nuget.org/packages/NuxPdf.Signing,
   https://www.nuget.org/packages/NuxPdf.Hyphenation,
   https://www.nuget.org/packages/NuxPdf.Fonts.Georgian,
   https://www.nuget.org/packages/NuxPdf.Fonts.Armenian and
   https://www.nuget.org/packages/NuxPdf.Fonts.Amharic are still free, or yours.

### 8. nuget.org: the trusted publishing policy

Only now, with steps 2 to 6 in place. Choose your user name, then "Trusted Publishing", and add
a policy with exactly these values. nuget.org compares them without regard to case.

| Field | Value |
| --- | --- |
| Policy owner | you, or the organization that is to own the packages |
| Repository Owner | `nuxtroncode` |
| Repository | `NuxPdf` |
| Workflow File | `publish.yml` (the file name only, without `.github/workflows/`) |
| Environment | `nuget` |

Microsoft's page says a policy also has scopes, which decide whether it may publish new
packages or only new versions of packages that exist, and a pattern for package names. The
first publish of a package creates it, so the scope has to allow new packages, and a pattern
has to match `NuxPdf`, `NuxPdf.Fonts`, `NuxPdf.Signing`, `NuxPdf.Hyphenation`, `NuxPdf.Fonts.Georgian`, `NuxPdf.Fonts.Armenian` and `NuxPdf.Fonts.Amharic`: `NuxPdf*` does. The page does not show that part of the form.

If the policy is made while the repository is private, it is active for 7 days only and
becomes permanent with the first publish; the 7 days can be started again.

**The name prefix.** Send a mail to account@nuget.org with your owner name on nuget.org, and
ask to reserve `NuxPdf` and `NuxPdf.*`. After that, nobody else can publish a package whose
name starts that way, and the packages show a mark that says so. The NuGet team decides; its
criteria are on the page under "Sources". This does not hold up the first release.

### 9. The sign-in step

Done. The owner approved the action that "The sign-in step" describes on 24 December 2026, and the step
is in publish.yml.

### 10. The switch, last

Settings, "Secrets and variables", Actions, the Variables tab, "New repository variable":
`NUGET_PUBLISHING_ENABLED` with the value `true`.

From then on the first job of a publish reads the environment `nuget` through GitHub's API and
fails, before the Publish job can start, unless the environment exists with a required reviewer,
without the administrators' bypass, and with `main` as its only branch. When all is
well, its log has the line "Environment OK", as in the first release.

## The sign-in step

publish.yml signs in with NuGet's trusted publishing: GitHub gives the job a short-lived token
that says which repository, workflow and environment it is running in; nuget.org checks that
against the policy above and returns an API key that is valid for one hour. No long-lived key is
stored anywhere.

This is the step "Sign in to NuGet" in [publish.yml](../.github/workflows/publish.yml):

```yaml
      - name: Sign in to NuGet
        id: login
        uses: NuGet/login@8d196754b4036150537f80ac539e15c2f1028841 # v1.2.0
        with:
          user: ${{ secrets.NUGET_USER }}
```

What the owner approved on 24 December 2026:

| | |
| --- | --- |
| Action | `NuGet/login`, https://github.com/NuGet/login |
| Made by | The NuGet team at Microsoft, in the `NuGet` organization on GitHub, which also holds the NuGet client and nuget.org itself. It is the action Microsoft's page on trusted publishing uses. |
| Licence | Apache License 2.0 |
| Version | v1.2.0, the newest release on 24 December 2026. Its tag and the tag `v1` both name the commit `8d196754b4036150537f80ac539e15c2f1028841`, read from the action's own repository. |
| What it does | Asks GitHub for the job's identity token, for the audience `https://www.nuget.org`. Sends it with the user name to `https://www.nuget.org/api/v2/token`. Gives the key that comes back to the next steps as `steps.login.outputs.NUGET_API_KEY`. |
| What it runs as | JavaScript on the runner (Node 24), inside the Publish job, after the approval. |
| What it can reach | The job's identity token, which the job already asks for with `id-token: write`, the user name, and the package files that are about to be published. The job has no other permission on the repository than reading the run's files, checks out no code, and uses no other action. |

Two things to know with it:

- The step names the action by the full hash of a commit, like every other action in this
  repository. A tag such as `v1` is moved by its makers to each new release; the hash stays the
  code that was looked at. "The actions the workflows use" says how a hash is raised.
- The key is valid for one hour and GitHub's token can be exchanged once, so the step sits
  directly before the pushes, and after the question to nuget.org:
  a run that has nothing to push never signs in.

Microsoft's page also shows the exchange done without an action, with `curl`, for GitLab. The
same could be written for GitHub, and then no third-party action would be needed. Microsoft does
not describe that for GitHub, so it would be ours to keep working.

## The actions the workflows use

The three workflow files use seven actions. Six are made by GitHub, in the `actions` organization,
under the MIT licence; the seventh is NuGet's, described above. Each is named by the full hash of a
commit, with the version beside it as a comment. Everything else in the workflows is a program the
runner already has: `gh`, `git`, `curl`, `perl`, `unzip` and `dotnet`.

| Action | Version | Commit | Used by |
| --- | --- | --- | --- |
| `actions/checkout` | v7.0.1 | `3d3c42e5aac5ba805825da76410c181273ba90b1` | CI; Release: "Version from the tag", "Main's CI run" and "Draft release"; Publish: "Fetch and check the packages" |
| `actions/setup-dotnet` | v6.1.0 | `0f4a354dd5547a28c70b7853dbd95d5b67886e73` | CI |
| `actions/setup-java` | v6.3.0 | `d1374f8ac74474200d16ef8ecee22c7ae7a51880` | CI |
| `actions/upload-artifact` | v7.0.2 | `cf430e030ddbb5b0abf93d22962f4752f3646cd9` | CI; Publish: "Fetch and check the packages" |
| `actions/cache` | v6.1.0 | `55cc8345863c7cc4c66a329aec7e433d2d1c52a9` | CI: keeps the test tools between the runs |
| `actions/attest` | v4.2.2 | `1e69f48acb82d1966a394da916b4c1698aa569d6` | Release: "Sign what was built" |
| `NuGet/login` | v1.2.0 | `8d196754b4036150537f80ac539e15c2f1028841` | Publish: "Publish" |

The Release workflow's "Build and pack" is CI itself. The Publish workflow's "Publishing
is switched off" uses no action at all, and "Publish" only the one that signs in. "Publish" is the job
that holds the identity token; its runner has `dotnet` (11.0.100 on 13 December 2026), which is all a push
needs. "Draft release" and "Fetch and check the packages" use that `dotnet` too: the package
check is a small program in [tools/PackageCheck](../tools/PackageCheck), which
`check-packages.sh` builds there when it runs. It uses no package, so nothing is fetched for it. It loads the build
for .NET 11 and so needs .NET 11 or later: on a runner without it, it refuses every package and says why.

The first four in the table are the commits that the newest release of each action named on 13 December 2026.
Until then the workflows used version 4 of each, which was written for Node.js 20 and warned in every
run that GitHub had deprecated it. What the release notes between the two say that touches
these workflows:

- All four run on Node.js 24 from their version 5 or 6 on, and need a runner of version 2.327.1
  or newer. GitHub's own runners, which every job here uses, are newer.
- `checkout` from 6 on keeps the credentials it leaves for git in a file of their own; every
  checkout here leaves none (`persist-credentials: false`). Version 7 refuses to check out the
  code of a fork's pull request in workflows started by `pull_request_target` or
  `workflow_run`; no workflow here is started by either.
- `upload-artifact` 7 can upload one file without packing it, when `archive: false` is set. It
  is not set here, so an artifact is still a folder that `gh run download` unpacks.
- `setup-dotnet` 5 dropped .NET versions that are no longer supported; CI asks for 10.0 and 11.0.
- `setup-java` 6 changed how it finds Zulu builds; CI asks for Temurin. From 6.3.0 it no longer
  turns compiler messages into annotations unless asked; CI compiles no Java.
- `setup-java` 6 also checks a JDK it downloads: against the checksum its maker publishes, and
  for Temurin against the package's signature as well. With `verify-signature` not set, as here,
  a signature that does not hold is a warning and not an error. A JDK the runner already has is
  not downloaded and not checked, and that is what CI got on 13 December 2026: its log says
  "Resolved Java 21.0.13+2 from tool-cache". To make a bad signature fail the build, set
  `verify-signature: true`; the action's page says what that costs when the maker changes its
  signing key.

To raise one:

1. Choose the release on the action's own page, for example
   https://github.com/actions/checkout/releases, and read what changed.
2. Ask the action's own repository, not a fork, which commit the release's tag names:

       gh api repos/actions/checkout/git/ref/tags/v7.0.1 --jq '.object.type, .object.sha'

   If the type is `commit`, that is the hash. If it is `tag`, the tag is an object of its own,
   and this gives the commit it names:

       gh api repos/actions/checkout/git/tags/<that sha> --jq '.object.type, .object.sha'

3. Replace the hash and the version in the comment, in every workflow file that names the
   action, and in the table above, through a pull request. CI runs with the new one before it is
   merged. The release and publish workflows do not run for a pull request: try them as
   "Versions" says, with a test tag.

## Sources

Read on 13 December 2026; the first, the third and the sign-in action's again on 24 December 2026.

- Trusted publishing, the policy fields, the one-hour key, the 7 days for a private repository:
  https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing
- Reserving a name prefix: https://learn.microsoft.com/en-us/nuget/nuget-org/id-prefix-reservation
- A version cannot be deleted; unlisting:
  https://learn.microsoft.com/en-us/nuget/nuget-org/policies/deleting-packages
- Symbols packages, and how long validation takes:
  https://learn.microsoft.com/en-us/nuget/create-packages/symbol-packages-snupkg
- `dotnet nuget push` and its options:
  https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-nuget-push
- The list of a package's versions on nuget.org, which needs no key and includes unlisted
  versions: https://learn.microsoft.com/en-us/nuget/api/package-base-address-resource
- The sign-in action, its inputs, its licence and its releases: https://github.com/NuGet/login
- Environments, required reviewers, the administrators' bypass, deployment branches, and which
  plans have them:
  https://docs.github.com/en/actions/how-tos/deploy/configure-and-manage-deployments/manage-environments
  and https://docs.github.com/en/actions/reference/workflows-and-actions/deployments-and-environments
- Reading an environment and its branch rules through the API:
  https://docs.github.com/en/rest/deployments/environments and
  https://docs.github.com/en/rest/deployments/branch-policies
- Rule sets for branches and tags, and the rules they offer:
  https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-rulesets/about-rulesets,
  https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-rulesets/creating-rulesets-for-a-repository
  and
  https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-rulesets/available-rules-for-rulesets
- The ways a pull request is merged, and how to allow only one:
  https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/configuring-pull-request-merges/about-merge-methods-on-github
- What a workflow's token may do by default:
  https://docs.github.com/en/repositories/managing-your-repositorys-settings-and-features/enabling-features-for-your-repository/managing-github-actions-settings-for-a-repository
- API keys on nuget.org, their scopes and patterns:
  https://learn.microsoft.com/en-us/nuget/nuget-org/scoped-api-keys
- What `setup-java` checks of a JDK it downloads:
  https://github.com/actions/setup-java#download-integrity-and-signatures
- The releases of the four actions and their notes: https://github.com/actions/checkout/releases,
  https://github.com/actions/setup-dotnet/releases, https://github.com/actions/setup-java/releases
  and https://github.com/actions/upload-artifact/releases
- Build provenance, its permissions, and how it is checked:
  https://docs.github.com/en/actions/how-tos/secure-your-work/use-artifact-attestations/use-artifact-attestations
  and https://github.com/actions/attest
- Naming an action by the hash of a commit:
  https://docs.github.com/en/actions/reference/security/secure-use
- How long GitHub keeps a run's artifacts:
  https://docs.github.com/en/actions/how-tos/manage-workflow-runs/remove-workflow-artifacts
- Starting a workflow by hand:
  https://docs.github.com/en/actions/reference/workflows-and-actions/events-that-trigger-workflows
