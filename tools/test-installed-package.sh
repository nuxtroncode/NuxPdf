#!/usr/bin/env bash
# Installs the packed NuxPdf package into a new project, as a developer does, and shows that what
# docs/guide/ai-assistants.md says of an installed package is true:
#   - installing copies nothing into the project;
#   - the command the page gives prints the folder, and under it the guide is where the page says,
#     byte for byte the repository's, with AGENTS.md and the skill beside it and the documentation comments
#     beside the assembly;
#   - the project takes the build for its own .NET, net10.0 or net11.0, and installing gives no warning;
#   - "dotnet list package" and obj/project.assets.json say what the page says they say;
#   - each of the five programs of the page, pasted into Program.cs as it is shown, builds and runs.
#   tools/test-installed-package.sh <folder holding the packages> <their version> <the repository they were built in> [<framework>]
# The project is made for .NET 10, or for net11.0 when that is named, and by the SDK of that version, as for somebody who has
# no other. That SDK has to be there; a later one beside it is not used.
# CI runs it after packing. Nothing is fetched: the project takes packages from that folder only.
# It unpacks them into a packages folder of its own, so that a NuxPdf of the same version that
# this machine installed earlier is not what gets looked at.
# tools/test-test-installed-package.sh holds it to packages it must refuse.
set -uo pipefail

usage="usage: test-installed-package.sh <folder> <version> <repository> [<framework>]"
packages=$(cd "${1:?$usage}" && pwd)
version=${2:?$usage}
repository=$(cd "${3:?$usage}" && pwd)
framework=${4:-net10.0}
export DOTNET_NOLOGO=true DOTNET_CLI_TELEMETRY_OPTOUT=true

work=$(mktemp -d)
trap 'cd /; rm -rf "${work:?}"' EXIT
failed=0
problem() { echo "FAIL: $*" >&2; failed=1; }
stop() { problem "$*"; exit 1; }
# dotnet takes and prints paths as the system writes them. Under Git Bash on Windows that is not
# how bash writes them.
system() { if command -v cygpath > /dev/null; then cygpath -w "$1"; else echo "$1"; fi; }
bash_path() { if command -v cygpath > /dev/null; then cygpath -u "$1"; else echo "$1"; fi; }

# A new console project with the package added: what "dotnet new console" and "dotnet add package
# NuxPdf" leave behind. The NuGet settings lie in the folder above, so the project holds two files.
project="$work/project/app"
mkdir -p "$project" "$work/files/fonts" "$work/programs"
NUGET_PACKAGES=$(system "$work/packages")
export NUGET_PACKAGES
cat > "$work/project/nuget.config" <<EOF
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="packed" value="$(system "$packages")" />
  </packageSources>
  <packageSourceMapping>
    <clear />
  </packageSourceMapping>
  <fallbackPackageFolders>
    <clear />
  </fallbackPackageFolders>
</configuration>
EOF
cat > "$work/project/global.json" <<EOF
{ "sdk": { "version": "${framework#net}.100", "rollForward": "latestMinor" } }
EOF
cat > "$project/app.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>$framework</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="NuxPdf" Version="$version" />
  </ItemGroup>
</Project>
EOF
echo 'Console.WriteLine("Hello, World!");' > "$project/Program.cs"
cd "$project" || exit 1
own() { find . -type f -not -path './obj/*' | sort; }
before=$(own)

# No build server is left running: one would keep the files of the project open.
dotnet restore --verbosity quiet -nodeReuse:false > "$work/log" 2>&1 \
  || { cat "$work/log" >&2; stop "the package NuxPdf $version could not be installed into a new project. Nothing was looked at."; }
# Such as that a package was made for another framework than the project's.
if grep -q -i "warning" "$work/log"; then problem "installing the package gives a warning: $(grep -i -m 3 "warning" "$work/log")"; fi
# The project gets no items or build steps from the package. NuGet writes what the packages of a
# project add to it into these two files when it installs them, before anything is built: a build
# file as an Import, and a content file as an item that names its package. A content file the
# package does not declare is compiled as C#, so it breaks the build that follows; it is caught
# here first, for what it is. Neither file is searched for the name NuxPdf: both hold the path of
# the packages folder, and that path may have the name in it.
given=$(grep -l -E "<Import|<NuGetPackageId>" obj/*.nuget.g.props obj/*.nuget.g.targets)
if [ -n "$given" ]; then
  added=$(awk '/<Import / { print; next } /<[A-Za-z]+ Include=/ { item = $0 } /<NuGetPackageId>/ { print item }' $given | tr -s ' ')
  problem "the package adds a content file or a build file to every project that installs it, which then compiles, copies or runs it: $added in $given"
fi
build() { dotnet build --output "$(system "$work/out")" --verbosity quiet -nodeReuse:false -p:UseSharedCompilation=false > "$work/log" 2>&1; }
build || { cat "$work/log" >&2; stop "a new project with the package NuxPdf $version could not be built. Nothing more was looked at."; }

# The command the page gives, and the paths the page gives under the folder it prints.
printed=$(dotnet nuget locals global-packages --list)
case $printed in
  "global-packages: "*) ;;
  *) stop "'dotnet nuget locals global-packages --list' printed '$printed', not one line that starts with 'global-packages: '" ;;
esac
folder=${printed#global-packages: }
installed="$(bash_path "$folder")"
installed="${installed%/}/nuxpdf/$version"
[ -d "$installed" ] || stop "there is no folder nuxpdf/$version under the folder the command printed, $folder"

[ "$(ls -A "$installed/docs/guide" 2>&1)" = "$(ls -A "$repository/docs/guide")" ] \
  || problem "docs/guide of the installed package does not hold the files of the repository's docs/guide. It holds: $(ls -A "$installed/docs/guide" 2>&1 | tr '\n' ' ')"
for page in "$repository/docs/guide"/*; do
  cmp -s "$page" "$installed/docs/guide/${page##*/}" || problem "docs/guide/${page##*/} of the installed package is not the repository's file"
done
for page in index.md ai-assistants.md; do
  [ -s "$installed/docs/guide/$page" ] || problem "the installed package has no docs/guide/$page"
done
cmp -s "$repository/docs/package/AGENTS.md" "$installed/AGENTS.md" \
  || problem "AGENTS.md at the root of the installed package is not the repository's docs/package/AGENTS.md"
cmp -s "$repository/docs/package/skills/nuxpdf/SKILL.md" "$installed/skills/nuxpdf/SKILL.md" \
  || problem "skills/nuxpdf/SKILL.md of the installed package is not the repository's docs/package/skills/nuxpdf/SKILL.md"
for build in net10.0 net11.0; do
  grep -q -F '<member name="M:NuxPdf.PdfDocument.Open(System.String,System.String)">' "$installed/lib/$build/NuxPdf.xml" 2> /dev/null \
    || problem "lib/$build/NuxPdf.xml of the installed package does not hold the documentation comments"
done
# Which build the project took: the one that lies beside its program.
cmp -s "$installed/lib/$framework/NuxPdf.dll" "$work/out/NuxPdf.dll" \
  || problem "a project for $framework does not take lib/$framework/NuxPdf.dll of the package. It took: $(grep -o -E '"lib/[^"]*/NuxPdf\.dll"' obj/project.assets.json | sort -u | tr '\n' ' ')"

# Installing copied nothing into the project, and nothing of the guide into what was built.
[ "$(own)" = "$before" ] || problem "installing the package changed the files of the project. Before: $(echo $before) After: $(own | tr '\n' ' ')"
copied=$(find . "$work/out" -iname '*.md' -o -iname 'AGENTS*' -o -type d \( -name guide -o -name skills \))
[ -z "$copied" ] || problem "installing the package put part of the guide or the skill into the project or its output: $copied"
# The one package the project names brought the fonts with it, as fonts.md says.
[ -d "${installed%/nuxpdf/*}/nuxpdf.fonts/$version" ] || problem "installing NuxPdf did not install NuxPdf.Fonts $version with it"

# What the page says the project itself tells: the version, the folder and the files.
dotnet list package > "$work/list" 2>&1
grep -q "Resolved" "$work/list" && grep -q -E "> NuxPdf +$version +$version" "$work/list" \
  || problem "'dotnet list package' does not print NuxPdf $version under 'Resolved': $(cat "$work/list")"
assets=obj/project.assets.json
key=${folder%[\\/]} # as JSON writes it: without the last separator, and with each \ twice
grep -q -F "\"${key//\\/\\\\}" "$assets" && grep -q -F '"packageFolders": {' "$assets" \
  || problem "$assets does not name the folder $folder under packageFolders"
grep -q -F "\"NuxPdf/$version\": {" "$assets" && grep -q -F '"docs/guide/ai-assistants.md"' "$assets" && grep -q -F '"AGENTS.md"' "$assets" \
  || problem "$assets does not list the files of the guide under libraries, in NuxPdf/$version"

# The five programs, taken from the page as the installed package has it. The fourth reads a picture and
# merges two PDF files, and the fifth reads a picture and a folder of fonts: the files they name are put there.
awk -v folder="$work/programs" '
  /^```csharp sample=/ { count++; out = folder "/" count ".cs"; next }
  /^```/ { out = ""; next }
  out != "" { print > out }' "$installed/docs/guide/ai-assistants.md"
count=$(find "$work/programs" -name '*.cs' | wc -l)
[ "$count" -eq 5 ] || problem "the page of the installed package shows $count programs, expected 5"
cp "$repository/tests/assets/logo.png" "$repository/tests/assets/photo.jpg" "$work/files/"
cp "$repository/tests/assets/DejaVuSans.ttf" "$repository/tests/assets/DejaVuSans-Bold.ttf" "$work/files/fonts/"
for number in 1 2 3 4 5; do
  program="$work/programs/$number.cs"
  [ -f "$program" ] || continue
  made=$(sed -n 's/.*\.Save("\([^"]*\)");.*/\1/p' "$program" | tail -n 1)
  cp "$program" Program.cs
  if ! build; then
    problem "program $number of the page does not build when it is pasted into Program.cs: $(grep -m 3 -E 'error|warning' "$work/log")"
    continue
  fi
  (cd "$work/files" && dotnet "$(system "$work/out/app.dll")") > "$work/log" 2>&1 \
    || { problem "program $number of the page builds and then fails: $(tail -n 5 "$work/log")"; continue; }
  [ "$(head -c 5 "$work/files/$made" 2> /dev/null)" = "%PDF-" ] || problem "program $number of the page did not make the PDF file $made"
  # The files the fourth program merges are made by the first and the third.
  if [ "$number" -eq 1 ]; then cp "$work/files/$made" "$work/files/a.pdf"; fi
  if [ "$number" -eq 3 ]; then cp "$work/files/$made" "$work/files/b.pdf"; fi
done

if [ "$failed" -ne 0 ]; then exit 1; fi
echo "The installed package OK in a project for $framework, which takes lib/$framework: NuxPdf $version copies nothing into a project, its guide is at nuxpdf/$version/docs/guide/ under the global packages folder, and the $count programs of ai-assistants.md build and run as shown."
