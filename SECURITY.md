# Security

## Report a fault in private

If you think you have found a security fault in NuxPdf, please do not open an issue: everybody can read issues.

Use GitHub's private form instead:
[report a vulnerability](https://github.com/nuxtroncode/NuxPdf/security/advisories/new). You need a GitHub account.
Only you and the maintainers can see the report.

## What counts

- A PDF, picture or font that makes a program with NuxPdf use far more time or memory than its size explains, or crash
  with something other than the exceptions the guide names.
- A file that makes NuxPdf read or write something it was not asked to.
- Data that stays in a saved file although NuxPdf says it was taken out.
- A weakness in how NuxPdf protects a file with a password.

If you are not sure, use the private form.

Permissions such as "no printing" are not a protection. Another program can ignore them, and the guide says so.

## What to send

- the version of NuxPdf, the version of .NET and the system;
- the shortest program that shows the fault;
- the file that causes it, if there is one, or a way to make it. Please send no real data of other people;
- what happens, and what you expected.

## Which versions are fixed

Only the newest version on nuget.org. A fixed version comes out under a new number; older ones are not changed. Until
1.0.0 comes out, the newest version is a release candidate: after it only faults are cured, and names marked obsolete go.

## What happens then

NuxPdf is a small project, so no date is promised. A maintainer reads the report, tries it, and answers in the report.
If it is a fault, it is fixed in private, a new version comes out, and then the fault is described in public. You
are named there if you want to be. Please keep it to yourself until then.
