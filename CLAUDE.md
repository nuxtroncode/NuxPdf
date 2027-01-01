# NuxPdf

A free, MIT-licensed PDF library for C# and .NET 10 and later. [CONTRIBUTING.md](CONTRIBUTING.md) has the rules for
a change, and [docs/working-agreement.md](docs/working-agreement.md) how it gets from a ticket to `main`.

## When a maintainer says "release"

Do the whole release as [docs/releasing.md](docs/releasing.md) describes it. In short:

1. Propose the version number, if none was named.
2. Check that CI on `main` is green on Linux and on Windows, and go through "Before you tag".
3. Set the tag, and watch the Release workflow make the draft.
4. Install the draft's packages in a new project, run the README's first program, and write the release notes.
5. Show the result, and **ask before you publish to nuget.org**. A published version can be hidden, but never
   replaced or deleted.
6. Start the Publish workflow, and give the maintainer the link to its run. A maintainer approves it there,
   never you.
7. When nuget.org lists all seven packages, install NuxPdf from there and try it. Then ask before you make the
   GitHub release public.

Only one release runs at a time, and nothing is merged while it runs.
