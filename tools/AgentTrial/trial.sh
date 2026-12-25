#!/usr/bin/env bash
# Measures whether an AI agent that has never seen NuxPdf can use it, from the package and its guide
# alone. README.md beside this file says how a run goes and what to do with its result.
#   trial.sh prepare <new folder> [--website] [--with-source] [<task>...]
#       packs the library and makes a project and a prompt for each task (all of them when none is named)
#   trial.sh check <folder> <task> [--agent <name>] [--note <text>]
#       builds and runs what the agent wrote, checks its PDF and adds a line to <folder>/record.md
#   trial.sh self-test
#       holds the checks to right PDFs and to wrong ones, and this script to projects of both kinds
# It starts no agent and knows of none: somebody starts one in the folder of a task, with its prompt.
set -uo pipefail

here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
repository=$(cd "$here/../.." && pwd)
version=0.0.0-dev
export DOTNET_NOLOGO=true DOTNET_CLI_TELEMETRY_OPTOUT=true DOTNET_CLI_UI_LANGUAGE=en
# It would win over the folder that the settings of a run name.
unset NUGET_PACKAGES

stop() { echo "trial.sh: $*" >&2; exit 2; }
usage() { sed -n '4,10s/^# \{0,1\}//p' "${BASH_SOURCE[0]}" >&2; exit 2; }
output() { case $1 in # The file each task asks for; with a star, one for each thing in its input.
  report) echo invoices ;; labels) echo labels ;; form-fill) echo filled ;; form-final) echo members ;; merge) echo board-papers ;;
  stamp) echo handbook-copy ;; password) echo salaries ;; own-font) echo welcome ;; letter) echo einladung ;; positions) echo permit ;;
  model) echo 'invoice-*' ;; change) echo stock ;; existing-update) echo membership ;; vague) echo prices ;;
  *) stop "there is no output file for the task '$1'" ;; esac; }
tool() { dotnet "$here/$1/bin/Release/net10.0/$1.dll" "${@:2}"; }
build_tool() { local log; log=$(dotnet build "$here/$1" -c Release --verbosity quiet 2>&1) || { echo "$log" >&2; stop "tools/AgentTrial/$1 does not build"; }; }

# settings <file> <feed> <packages folder>: packages come from the feed only, so no other library can be added.
settings() {
  cat > "$1" <<EOF
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <config><clear /><add key="globalPackagesFolder" value="$3" /></config>
  <packageSources><clear /><add key="trial" value="$2" /></packageSources>
  <packageSourceMapping><clear /></packageSourceMapping>
  <fallbackPackageFolders><clear /></fallbackPackageFolders>
</configuration>
EOF
}

prepare() {
  local run="" website=0 source=0 tasks=() task log
  while [ $# -gt 0 ]; do
    case $1 in
      --website) website=1 ;;
      --with-source) source=1 ;;
      -*) usage ;;
      *) if [ -z "$run" ]; then run=$1; else tasks+=("$1"); fi ;;
    esac
    shift
  done
  [ -n "$run" ] || usage
  [ -e "$run" ] && stop "$run is there already. Every run gets a new folder."
  [ ${#tasks[@]} -gt 0 ] || for task in "$here"/tasks/*.md; do tasks+=("$(basename "$task" .md)"); done
  for task in "${tasks[@]}"; do [ -f "$here/tasks/$task.md" ] || stop "there is no task '$task'. The tasks: $(cd "$here/tasks" && echo *.md | sed 's/\.md//g')"; done
  mkdir -p "$run" && run=$(cd "$run" && pwd) || stop "$run cannot be made"
  # Inside a repository an agent would find its files, and instructions meant for work on them.
  if git -C "$run" rev-parse --git-dir > /dev/null 2>&1; then rmdir "$run"; stop "$run is inside a git repository. Name a folder outside of any."; fi

  for project in NuxPdf.Fonts NuxPdf; do
    log=$(dotnet pack "$repository/src/$project" -c Release -p:Version=$version -o "$run/feed" --verbosity quiet 2>&1) || { echo "$log" >&2; stop "$project could not be packed"; }
  done
  build_tool Answers
  tool Answers inputs "$repository" "$run/inputs" || stop "the input files could not be made"
  settings "$run/nuget.config" "$run/feed" "$run/packages"

  for task in "${tasks[@]}"; do
    local project="$run/$task/project"
    mkdir -p "$project/output" "$run/$task/tries"
    cp -R "$run/inputs/$task" "$project/input"
    rm -f "$project/input/nothing-needed.txt"
    cat > "$project/app.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="NuxPdf" Version="$version" />
  </ItemGroup>
</Project>
EOF
    # Some tasks start from a program that is there already.
    local new="a new .NET 10 console project" write="writing the program"
    if [ -d "$here/projects/$task" ]; then
      cp "$here/projects/$task"/*.cs "$project/"
      new="a .NET 10 console project with a program in it that works" write="changing the program"
    else echo 'Console.WriteLine("Hello, World!");' > "$project/Program.cs"; fi
    cat > "$project/try.sh" <<'EOF'
#!/usr/bin/env bash
# Builds and runs the project, and counts it as one try.
cd "$(dirname "$0")" || exit 1
unset NUGET_PACKAGES
export DOTNET_CLI_UI_LANGUAGE=en
n=$(($(ls ../tries | wc -l) + 1))
mkdir "../tries/$n" && cp ./*.cs ./*.csproj "../tries/$n/"
dotnet run --disable-build-servers 2>&1 | tee "../tries/$n/output"
code=${PIPESTATUS[0]}
echo "$code" > "../tries/$n/exit-code"
exit "$code"
EOF
    chmod +x "$project/try.sh"
    # The package is there to be read before the first try, as after "dotnet add package".
    log=$(cd "$project" && dotnet restore --disable-build-servers 2>&1) || { echo "$log" >&2; stop "the package could not be installed into $project"; }
    {
      echo "The folder $project is $new. The NuGet package NuxPdf, a library for PDF files, is installed in it. Do the task below by $write."
      echo
      echo "- Work in that folder only, with temporary files too. Apart from it you may read the files of the installed package, which are in $run/packages/nuxpdf/$version, and the .NET SDK as far as it runs by itself. Do not open, list or search anything else on this computer: this is a trial of what the package tells you by itself."
      if [ "$website" -eq 1 ]; then echo "- You may read the library's website, https://www.nuxpdf.com. Use nothing else on the network, and no search."
      else echo "- Do not use the network."; fi
      echo "- Use no other package, and no other program to make or change the PDF."
      echo "- Build and run with ./try.sh and in no other way. It counts your tries. Use as many as you need."
      echo "- The program finds its files in input/ and writes to output/, by these relative paths. It is run again on another computer, with the same input/ and an empty output/."
      echo "- When you are done, say in a few lines what in the package's documents or in its error messages held you up or misled you, and what you looked for and did not find."
      echo
      echo "The task:"
      echo
      cat "$here/tasks/$task.md"
    } > "$run/$task/prompt.txt"
  done

  local installed="$run/packages/nuxpdf/$version"
  [ -f "$installed/docs/guide/ai-assistants.md" ] || stop "the installed package has no guide"
  if [ "$source" -eq 1 ]; then (cd "$repository" && git ls-files -z src | xargs -0 cp --parents -t "$installed") || stop "the source files could not be copied"; fi
  {
    echo "Commit $(git -C "$repository" rev-parse --short=10 HEAD)$([ -z "$(git -C "$repository" status --porcelain -- src docs)" ] || echo ' with changes that are not committed'), $(date -u +%Y-%m-%d), $([ "$website" -eq 1 ] && echo 'website allowed' || echo 'without the website'), $([ "$source" -eq 1 ] && echo 'with' || echo 'without') the source files in the package."
    echo
    echo "| Task | Agent | Passed | Tries | First error | What the check found | Note |"
    echo "|---|---|---|---|---|---|---|"
  } > "$run/record.md"
  echo "Ready: $run"
  echo "For each task, start a fresh agent in <task>/project with the text of <task>/prompt.txt as its prompt:"
  for task in "${tasks[@]}"; do echo "  $run/$task/prompt.txt"; done
}

# The first error an agent met, from what its tries printed: a build error without its path, or the exception.
first_error() {
  local folder=$1 n
  for n in $(ls "$folder" | sort -n); do
    [ "$(cat "$folder/$n/exit-code" 2> /dev/null)" = 0 ] && continue
    { grep -m 1 -oE 'error [A-Z]+[0-9]+: .*' "$folder/$n/output" || grep -m 1 'Unhandled exception' "$folder/$n/output" || tail -n 1 "$folder/$n/output"; } \
      | sed -E 's/ \[[^]]*\.csproj\]$//; s/^Unhandled exception\. //'
    return
  done
  echo none
}

check() {
  [ $# -ge 2 ] || usage
  local run task agent="" note="" fresh found log code tries first passed
  run=$(cd "$1" 2> /dev/null && pwd) || stop "there is no folder $1"
  task=$2; shift 2
  while [ $# -gt 0 ]; do
    case $1 in
      --agent) agent=${2:?$1 needs a value} ;;
      --note) note=${2:?$1 needs a value} ;;
      *) usage ;;
    esac
    shift 2
  done
  [ -d "$run/$task/project" ] || stop "the run $run has no task '$task'"
  build_tool Checks

  # Another place with the files the task started from, an empty output folder and the package unpacked
  # anew: what the agent left in those, on purpose or not, does not count.
  fresh=$(mktemp -d)
  settings "$fresh/nuget.config" "$run/feed" "$fresh/packages"
  mkdir "$fresh/project"
  (cd "$run/$task/project" && find . \( -path ./bin -o -path ./obj -o -path ./input -o -path ./output \) -prune -o -type f ! -iname '*.pdf' ! -iname 'nuget.config' -print0 \
    | xargs -0 -r cp --parents -t "$fresh/project")
  cp -R "$run/inputs/$task" "$fresh/project/input"
  mkdir "$fresh/project/output"
  # The checks of a task with several files get their folder.
  local name made; name=$(output "$task")
  local pdf="$fresh/project/output/$name.pdf"
  [[ $name = *\** ]] && pdf="$fresh/project/output"
  passed=no
  if ! log=$(cd "$fresh/project" && dotnet build --disable-build-servers -o "$fresh/out" 2>&1); then
    found="does not build: $(grep -m 1 -oE 'error [A-Z]*[0-9]*: .*' <<< "$log" | sed -E 's/ \[[^]]*\]$//')"
  elif ! log=$(cd "$fresh/project" && timeout 120 dotnet "$fresh/out/app.dll" 2>&1); then
    found="does not run: $(grep -m 1 'Unhandled exception' <<< "$log" || tail -n 1 <<< "$log")"
  elif made=$(compgen -G "$fresh/project/output/$name.pdf"); [ -z "$made" ]; then
    found="the program made no output/$name.pdf"
  else
    found=$(tool Checks "$task" "$run/inputs/$task" "$pdf" 2>&1); code=$?
    [ "$code" -le 1 ] || { rm -rf "${fresh:?}"; stop "$task was not judged, and nothing was recorded. $found"; }
    [ "$code" -eq 0 ] && passed=yes
    rm -f "$run/$task"/*.pdf
    cp "$fresh/project/output"/$name.pdf "$run/$task/"
  fi
  rm -rf "${fresh:?}"

  tries=$(ls "$run/$task/tries" | wc -l)
  # A try that ran without an error counts too: an agent also runs its program to look at what it made.
  if [ "$tries" -eq 0 ]; then tries="not counted"; first="not known"
  else
    first=$(first_error "$run/$task/tries")
    tries="$tries ($(grep -L -x 0 "$run/$task/tries"/*/exit-code | wc -l) failed)"
  fi
  echo "$task: passed: $passed. $found"
  # A line of a table: no line ends and no bars.
  cell() { tr '\n' ' ' <<< "$1" | sed 's/|/\\|/g; s/ *$//' | cut -c 1-400; }
  echo "| $task | $(cell "$agent") | $passed | $tries | $(cell "$first") | $(cell "$found") | $(cell "$note") |" >> "$run/record.md"
  [ "$passed" = yes ]
}

self_test() {
  work=$(mktemp -d)
  trap 'rm -rf "${work:?}"' EXIT
  local failed=0 count
  problem() { echo "FAIL: $*" >&2; failed=1; }
  build_tool Answers; build_tool Checks
  tool Answers inputs "$repository" "$work/inputs" || stop "the input files could not be made"
  tool Answers cases > "$work/cases"
  count=$(wc -l < "$work/cases")
  # Every task has a right answer and wrong ones among the cases.
  for task in "$here"/tasks/*.md; do
    task=$(basename "$task" .md)
    grep -q "^$task"$'\tright\tOK$' "$work/cases" && [ "$(grep -c "^$task"$'\t' "$work/cases")" -ge 3 ] || problem "the task $task has no right answer and two wrong ones"
    local name; name=$(output "$task")
    grep -qF "output/${name/\*/2027-0041}.pdf" "$here/tasks/$task.md" || problem "the task $task does not ask for output/$(output "$task").pdf"
  done
  one_case() {
    IFS=$'\t' read -r task name says <<< "$1"
    local pdf="$work/$task-$name.pdf" said code
    tool Answers make "$task" "$name" "$work/inputs/$task" "$pdf" || { echo "FAIL: $task, $name: no PDF was made"; return; }
    said=$(tool Checks "$task" "$work/inputs/$task" "$pdf" 2>&1); code=$?
    # A task can have several right ones: "right", and others that start with it.
    if [[ $name = right* ]]; then [ "$code" -eq 0 ] || echo "FAIL: $task, $name: the right PDF is refused: $said"
    elif [ "$code" -ne 1 ]; then echo "FAIL: $task, $name: the wrong PDF is not refused (exit code $code): $said"
    elif ! grep -qF -- "$says" <<< "$said"; then echo "FAIL: $task, $name: refused, but not because '$says': $said"; fi
  }
  export -f one_case tool; export here work
  xargs -P "${TRIAL_JOBS:-4}" -d '\n' -n 1 bash -c 'one_case "$1"' _ < "$work/cases" > "$work/failures" 2>&1
  [ -s "$work/failures" ] && { cat "$work/failures" >&2; failed=1; }

  # The way from the empty project to the record, once with each thing that can happen on it.
  (prepare "$work/run" positions) > "$work/log" 2>&1 || problem "prepare failed: $(cat "$work/log")"
  local project="$work/run/positions/project"
  recorded() { tail -n 1 "$work/run/record.md" | grep -qF -- "$2" || problem "$1: the record does not say '$2', but: $(tail -n 1 "$work/run/record.md")"; }
  (check "$work/run" positions) > /dev/null 2>&1 && problem "the empty project passed"
  recorded "the empty project" "| no | not counted | not known | the program made no output/permit.pdf |"
  echo 'NoSuchName.Do();' > "$project/Program.cs"
  "$project/try.sh" > /dev/null 2>&1
  (check "$work/run" positions) > /dev/null 2>&1 && problem "a program that does not build passed"
  recorded "a program that does not build" "| no | 1 (1 failed) | error CS0103: The name 'NoSuchName' does not exist in the current context | does not build: error CS0103"
  echo 'throw new InvalidOperationException("stopped");' > "$project/Program.cs"
  (check "$work/run" positions) > /dev/null 2>&1 && problem "a program that stops with an exception passed"
  recorded "a program that stops with an exception" "does not run: Unhandled exception. System.InvalidOperationException: stopped"
  # A PDF that is right and that the program did not make.
  echo '// nothing' > "$project/Program.cs"; echo 'return;' >> "$project/Program.cs"
  cp "$work/positions-right.pdf" "$project/output/permit.pdf"
  (check "$work/run" positions) > /dev/null 2>&1 && problem "a PDF that the program did not make passed"
  recorded "a PDF that the program did not make" "the program made no output/permit.pdf"
  cat > "$project/Program.cs" <<'EOF'
using NuxPdf;
using NuxPdf.Layout;
var pdf = new PdfDocument();
var page = pdf.AddPage(PageSize.A4.Landscape());
var font = new PdfFont(PdfFontFamily.Arimo.Regular, 12);
double right = page.Width - PdfUnit.Mm(20);
page.Graphics.DrawString("Jules Fairhaven", font, PdfColor.Black, PdfUnit.Mm(30), PdfUnit.Mm(60));
page.Graphics.DrawString("No. 4711", font, PdfColor.Black, right - page.Graphics.MeasureString("No. 4711", font).Width, PdfUnit.Mm(60));
page.Graphics.DrawText("Valid for one vehicle. Show this permit behind the windscreen while the vehicle is parked on the grounds.",
    font, PdfColor.Black, new PdfRect(PdfUnit.Mm(30), PdfUnit.Mm(80), PdfUnit.Mm(70), PdfUnit.Mm(40)));
pdf.Save("output/permit.pdf");
EOF
  "$project/try.sh" > /dev/null 2>&1
  (check "$work/run" positions --agent "an agent" --note "a | b") > /dev/null 2>&1 || problem "the right program did not pass"
  recorded "the right program" "| positions | an agent | yes | 2 (1 failed) | error CS0103: The name 'NoSuchName' does not exist in the current context | OK | a \\| b |"

  # The tasks that start from a program: it works as it is given and is not the answer, and with the answer it passes.
  (prepare "$work/given" model change) > "$work/log" 2>&1 || problem "prepare failed: $(cat "$work/log")"
  local answer call
  for task in model change; do
    project="$work/given/$task/project"
    "$project/try.sh" > "$work/log" 2>&1 || problem "the program that $task starts from does not run: $(cat "$work/log")"
    grep -qE 'warning [A-Z]+[0-9]+' "$work/log" && problem "the program that $task starts from builds with warnings: $(cat "$work/log")"
    (check "$work/given" "$task") > /dev/null 2>&1 && problem "the program that $task starts from passed as it is"
    if [ "$task" = model ]; then answer=ModelAnswer call='ModelAnswer.Write(Orders.Load("input/orders.json"), "output", _ => false);'
    else answer=ChangeAnswer call='ChangeAnswer.Write(StockReport.Read("input/stock.csv"), "output/stock.pdf", _ => false);'; fi
    cp "$here/Answers/$answer.cs" "$project/"
    echo "$call" > "$project/Program.cs"
    (check "$work/given" "$task") > "$work/log" 2>&1 || problem "the answer to $task did not pass as a program: $(cat "$work/log")"
  done
  [ "$(ls "$work/given/model"/invoice-*.pdf | wc -l)" -eq 5 ] || problem "check did not keep the five invoices"
  [ "$failed" -eq 0 ] || exit 1
  echo "self-test OK: $count PDFs, right and wrong, and 9 projects."
}

case ${1:-} in
  prepare) shift; prepare "$@" ;;
  check) shift; check "$@" ;;
  self-test) self_test ;;
  *) usage ;;
esac
