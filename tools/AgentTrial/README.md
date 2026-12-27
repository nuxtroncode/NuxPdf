# The agent trial

Can an AI agent that has never seen NuxPdf use it, given only the package and the guide inside it?
Fourteen tasks in plain words, such as a developer would write, are given to fresh agents, one agent a
task. A program that does not listen to the agent then says whether each PDF is what was asked for.

It costs tokens, so it runs before a release and when the guide has changed a lot, not on every pull
request, and not in CI.

| Task | What is asked for | What the check looks at besides `qpdf --check` |
|---|---|---|
| `report` | A table of 90 invoices over several pages | Every row and its place, the column names and "Page 1 of 3" on every page, the total, right-hand edges, A4 |
| `labels` | 40 addresses on sheets of 30 labels | Each line inside its own label, nothing else printed, real size asked of the viewer |
| `form-fill` | A form filled in that stays a form | Values of the fields, and that the page shows them |
| `form-final` | The form for three people in one file, no longer a form | No field left; name, tick and button painted in place for each person |
| `merge` | Two files and two pages of a third | Which page is where, page sizes, the title |
| `stamp` | A text in the corner of every page | Its place on pages of three sizes and one stored sideways, and that the pages kept their text |
| `password` | A file for staff to read and print | No opening without a password, what each password allows, AES-256 |
| `own-font` | Three languages in a font from a file | Only that font, regular and bold, embedded; the text |
| `letter` | A German letter for a screen reader | veraPDF's PDF/UA-1 rules, the language, the tags and the picture's description |
| `positions` | Text on a printed permit, in millimetres | Places from the left, right and top, wrapping inside a box, embedded fonts |
| `model` | German invoices from the order classes a project already has, a file for each order | Every value in its row or line, the sums, no line for a value that is missing, the order over several pages, the long name, the order without lines |
| `change` | Changes to a program that makes a report | The new column, order, subtotals, landscape and footer; and that the rest is as in the PDF the program made before |
| `existing-update` | A form filled in from JSON, a stamp, a page out and a page in, in a file with bookmarks | The new parts; and that the words, look, links, bookmarks and fields of the pages that stay are as they were |
| `vague` | "Make us a price list": hardly more is said | What any good one has, see below |

The first ten ask for one thing each, and say how it has to be. The last four are what a developer more
often has: classes and data, a program that works, a file from somebody else, or a wish in two sentences.
`model` and `change` start from the code in `projects/<task>`.

### What a right answer cannot fail

A check may hold only what the task says, or what no reader would forgive. For the last four:

- **Text is looked for by where its words are**, not by their order in the file. It may be broken into
  lines, inside a word too, and be in any font, size and color.
- **A value is looked for in the row or line of its name**, to its right. Column widths, lines, shading and
  whether the sums are part of the table are free. `model` and `change` ask for right-aligned amounts, so
  those have to end at one place.
- **The amounts of `model` can be rounded in one way only**: a discount comes out in whole cents for each
  tax rate and no tax at half a cent. The check refuses to judge data where that is not so. The minus of the
  discount may be a hyphen, a minus sign or left out.
- **`change` compares what a change of the paper leaves alone**: the texts above the table and their distance
  from the edges they were aligned to, the size of letters, the fonts, the shading of a row and of the
  column names, title, author and language. It does not compare column widths, where pages end or how the new
  rows look. The new rows may bring in more fonts.
- **`existing-update` compares each page that stays with the same page before**, painted by the same program
  and outside the stamp and the fields. The stamp may have any font, size and color, and the new page may
  be drawn or laid out.
- **`vague` holds this and no more:** A4, either way up; each name whole and with its price, in any case
  of letters and with any currency, comma or point; the categories named and their products together, read
  line by line or by two or three columns; page numbers in any form where products are on more than one page,
  also when a cover is not counted; no name of a category or line of column names left alone at the foot of
  a page; and the faults of the next point.
- **No page has text that is off the page or less than 8 points (3 mm) from its edge, drawn over other text,
  or cut off.** Ordinary printers leave that edge white. The middle half of two words has to overlap before
  they count as drawn over each other, so close lines pass. A word counts as cut off when nothing is painted
  where its letters stand or at one of its ends. Turned text and marks without a letter or digit are not
  judged by this.

What the checks cannot see: the warnings NuxPdf lists for the program (`Warnings`), only their results on
the page and those of `qpdf --check`; a picture or a filled shape that covers part of a text, except on the
pages of `existing-update` that stay; whether a currency is given; and whether a page looks good. So open
the PDFs, above all that of `vague`.

## What it needs

Linux, bash, git, the .NET 11 SDK to pack NuxPdf and the .NET 10 runtime beside it; `qpdf`; `pdftotext` and `pdftoppm` from Poppler (the `pdftotext`
of Xpdf has no `-bbox`); `verapdf` on the `PATH`; Java, and `NUXPDF_PDFBOX_JAR` with the path of PDFBox's jar.
`.github/workflows/ci.yml` has the versions CI uses. When a tool is missing, `check` says so, judges
nothing and records nothing.

## A run

1. `tools/AgentTrial/trial.sh self-test` (some minutes; `TRIAL_JOBS=14` runs 14 cases at once instead of 4).
   It makes right PDFs and wrong ones for every task and shows that the checks tell them apart, each wrong
   one for its own reason. Do not start a trial while it fails.
2. `tools/AgentTrial/trial.sh prepare <new folder>` packs the library into that folder and makes a
   project and a prompt for each task. The folder must lie outside any git repository. Name tasks
   after it to prepare only those.
   - `--website` lets the agent read www.nuxpdf.com.
   - `--with-source` puts the files of `src/` beside the guide in the installed package.
3. For each task start a new agent in `<folder>/<task>/project` and give it the text of
   `<folder>/<task>/prompt.txt`, as it is. Which assistant, and how it is started, is up to you. Each
   task has a folder of its own, so several agents can work at once. Do not help. When the agent asks
   something, answer that it should decide.
   - It must know nothing of NuxPdf: no earlier conversation, no memory, no instructions from this
     repository. If it is started by another agent, see that those are not passed on.
   - The prompt forbids it to look outside its folder and the package. Nothing enforces that, so
     read in its transcript what it opened, and discard a run that looked elsewhere.
4. `tools/AgentTrial/trial.sh check <folder> <task> --agent "<name and version>" --note "<text>"`
   copies the program to a new place, unpacks the package anew, builds, runs and checks. It adds a
   line to `<folder>/record.md`: passed or not, how many tries and how many of them failed, the first
   error the agent met, and what the check found. In the note goes what only the transcript tells: what
   it stumbled over and, with `--with-source`, whether it opened the source files. The program is run
   as you, without a sandbox, as the agent's own tries were.
5. Open the PDFs, which `check` leaves in `<folder>/<task>/`. The checks know where the text is, not
   whether the page looks good, whether something is drawn over the text, or how large the letters are.
6. Put `record.md` on the ticket of the release.

A full measurement is all tasks, once without and once with `--website`, and, until it is decided
whether the package should carry the source, once with `--with-source`.

## What it costs

In the first small trial (23 December 2026, two tasks, Claude Sonnet) an agent used 70,000 and 101,000
tokens and took under a minute. Fourteen tasks would be about 1.2 million tokens at that rate; that is a
projection from two, and the last four tasks are longer. Other assistants differ. `check` takes some seconds
a task and costs none.

## From a failure to a fix

A failure is taken for a fault of NuxPdf until something else is shown. Read the transcript for the
first moment the agent went wrong, and ask what it had read by then:

| What happened | What to change |
|---|---|
| It wrote a name that does not exist | The guide page it had read, or "Mistakes to avoid" in `docs/guide/ai-assistants.md` |
| It did not find the page that has the answer | The page's `description`, and the line in `docs/guide/index.md` |
| It read the page and did something else | The words of the page, or its sample |
| An error message did not lead it to the right call | The message in `src/`, with a test |
| It built and ran, nothing complained, and the PDF is wrong | A warning or an exception where there is none, or a row in "Mistakes to avoid" |
| The PDF is right and the check refuses it | The check here, with the case added to `Answers/Program.cs` |
| The task can be read in two ways | The task, and the run is repeated for it |

Each becomes a fix or a ticket. Then the task runs again with a new agent, because one that has
failed knows more than a stranger does. Do not write a task's solution into the guide to make it
pass: the fix has to help a developer with another document. One run of one agent is also luck, so a
task that failed once and then passed without a change is worth a third run. A pass can need a fix as
well: read what the agents say held them up.

## Changing it

A task is `tasks/<name>.md`, its output file in `output` in `trial.sh`, its check in `Checks/Program.cs`,
and its files, its right PDF and its wrong ones in `Answers/Program.cs`. The four longer tasks have a file
each in `Checks` and `Answers`, and their data are in `Answers/Data.cs`. Code that a task starts from is in
`projects/<name>`, where it replaces the empty `Program.cs`. A case whose name starts with `right` has to
pass: add one for every right PDF that a check has refused. The text of a task names no class or method of
NuxPdf, and asks for everything the check looks at; only `vague` leaves to the agent what goes without
saying. `Checks` never references NuxPdf.
