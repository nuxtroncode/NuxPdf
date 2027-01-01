#!/usr/bin/env bash
# Installs the packed packages with the fonts of one language, NuxPdf.Fonts.Georgian and its like, into new projects, as a developer does, and writes with them:
#   - each brings NuxPdf and NuxPdf.Fonts along and nothing else, and installing gives no warning;
#   - the line that the warning of NuxPdf names takes the warning away, for a document and for drawn text;
#   - the assembly beside the program holds the licence of the font;
#   - all of them work in one program, and with an older C#, which calls the method in place of the property;
#   - a project with NuxPdf alone gets none of them.
#   tools/test-installed-languages.sh <folder holding the packages> <their version> [<framework>]
# The projects are made for .NET 10, or for net11.0 when that is named, and by the SDK of that version.
# CI runs it after packing. Nothing is fetched: the packages come from that folder only.
set -uo pipefail

usage="usage: test-installed-languages.sh <folder> <version> [<framework>]"
packages=$(cd "${1:?$usage}" && pwd)
version=${2:?$usage}
framework=${3:-net10.0}
export DOTNET_NOLOGO=true DOTNET_CLI_TELEMETRY_OPTOUT=true

work=$(mktemp -d)
trap 'cd /; rm -rf "${work:?}"' EXIT
fail() { if [ -f "$work/log" ]; then cat "$work/log" >&2; fi; echo "FAIL: $*" >&2; exit 1; }
system() { if command -v cygpath > /dev/null; then cygpath -w "$1"; else echo "$1"; fi; }

cat > "$work/nuget.config" <<EOF
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="packed" value="$(system "$packages")" />
  </packageSources>
  <fallbackPackageFolders>
    <clear />
  </fallbackPackageFolders>
</configuration>
EOF
echo "{ \"sdk\": { \"version\": \"${framework#net}.100\", \"rollForward\": \"latestMinor\" } }" > "$work/global.json"

# project <folder> <package>...: a new project with these packages. Another line for its properties can stand in $properties.
properties=""
project() {
  local folder=$1 id references=""
  shift
  for id in "$@"; do references+="    <PackageReference Include=\"$id\" Version=\"$version\" />"$'\n'; done
  mkdir "$work/$folder"
  cat > "$work/$folder/app.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>$framework</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    $properties
  </PropertyGroup>
  <ItemGroup>
$references  </ItemGroup>
</Project>
EOF
}

# program <folder> <text> <fonts, as a program writes them, with commas between>: writes the text without the fonts and with them.
program() {
  cat > "$work/$1/Program.cs" <<EOF
using NuxPdf;
using NuxPdf.Layout;

const string Text = "$2";
PdfFontFamily[] fonts = [$3];
var doc = new Document { Title = "Invoice", Language = "en-GB", PdfA = PdfALevel.A2u };
doc.AddSection().AddParagraph("No. 42: " + Text);
doc.Render();
foreach (var warning in doc.Warnings) Console.WriteLine(warning.Message);
doc.Font = PdfFontFamily.Arimo.WithFallback(fonts);
var pdf = PdfDocument.Open(doc.ToArray());

var drawn = new PdfDocument();
using (var g = drawn.AddPage(PageSize.A4).CreateGraphics())
    g.DrawString(Text, new PdfFont(PdfFontFamily.Arimo.Bold, 12).WithFallback([.. fonts.Select(font => font.Bold)]), PdfColor.Black, 72, 72);
Console.WriteLine($"{doc.Warnings.Count + drawn.Warnings.Count} warnings with the fonts, {pdf.Pages.Count} page.");
EOF
}

# run <folder> <what it is>: installs, builds and runs; what it says is in $said. Each has packages and results of its own.
run() {
  export NUGET_PACKAGES; NUGET_PACKAGES=$(system "$work/$1/packages")
  cd "$work/$1" || exit 1
  dotnet restore --verbosity quiet -nodeReuse:false > "$work/log" 2>&1 || fail "$2: the packages of version $version could not be installed into a new project"
  if grep -q -i warning "$work/log"; then fail "$2: installing gives a warning"; fi
  installed=$(cd "$work/$1/packages" && echo *)
  dotnet build --no-restore --output "$(system "$work/$1/out")" --verbosity quiet -nodeReuse:false -p:UseSharedCompilation=false > "$work/log" 2>&1 \
    || fail "$2: the program could not be built"
  if grep -q -i ': warning' "$work/log"; then fail "$2: building gives a warning"; fi
  cmp -s "$work/$1/packages/nuxpdf/$version/lib/$framework/NuxPdf.dll" "$work/$1/out/NuxPdf.dll" || fail "$2: a project for $framework does not take the build of NuxPdf for it"
  said=$(dotnet "$(system "$work/$1/out/app.dll")" 2> "$work/log") || fail "$2: the program stopped"
}

project alone NuxPdf
echo 'Console.WriteLine(NuxPdf.PageSize.A4.Width > 0);' > "$work/alone/Program.cs"
run alone "NuxPdf alone"
[ "$installed" = "nuxpdf nuxpdf.fonts" ] || fail "installing NuxPdf installed: $installed"

good="0 warnings with the fonts, 1 page."
while read -r language script text; do
  id="NuxPdf.Fonts.$language"
  project "$language" "$id"
  program "$language" "$text" "PdfFontFamily.$language"
  run "$language" "$id" < /dev/null
  [ "$installed" = "nuxpdf nuxpdf.fonts nuxpdf.fonts.$(tr '[:upper:]' '[:lower:]' <<< "$language")" ] || fail "installing $id installed: $installed"
  { [ "$(wc -l <<< "$said")" -eq 2 ] && [ "$(tail -n 1 <<< "$said")" = "$good" ]; } || fail "the program with $id said: $said"
  # The warning names this package and this line.
  grep -q -F "Add the package $id, and put its font behind yours, after any that is there: doc.Font = PdfFontFamily.Arimo.WithFallback(PdfFontFamily.$language)," <<< "$said" \
    || fail "the warning without the font does not name $id and its line: $said"
  grep -q -a "Copyright 2022 The Noto Project Authors (https://github.com/notofonts/$script)" "$work/$language/out/$id.dll" || fail "$id.dll does not hold the licence of its font"
done <<'EOF'
Georgian georgian ინვოისი
Armenian armenian Հաշիվ
Amharic ethiopic ደረሰኝ
EOF

all=(NuxPdf.Fonts.Georgian NuxPdf.Fonts.Armenian NuxPdf.Fonts.Amharic)
project together "${all[@]}"
program together "ინვოისი, Հաշիվ, ደረሰኝ" "PdfFontFamily.Georgian, PdfFontFamily.Armenian, PdfFontFamily.Amharic"
run together "the three packages in one program"
{ [ "$(wc -l <<< "$said")" -eq 4 ] && [ "$(tail -n 1 <<< "$said")" = "$good" ]; } || fail "the program with the three packages said: $said"

# What the guide says for a project that stays with an older C#.
properties="<LangVersion>13</LangVersion>"
project older "${all[@]}"
program older "ინვოისი, Հաշիվ, ደረሰኝ" "GeorgianFontFamily.get_Georgian(), ArmenianFontFamily.get_Armenian(), AmharicFontFamily.get_Amharic()"
run older "the three packages with C# 13"
[ "$(tail -n 1 <<< "$said")" = "$good" ] || fail "the program in C# 13 said: $said"
echo "test-installed-languages.sh OK: ${all[*]} $version each write their language in a new project for $framework, and together, and NuxPdf alone brings none of them."
