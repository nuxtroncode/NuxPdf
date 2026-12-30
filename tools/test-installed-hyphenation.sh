#!/usr/bin/env bash
# Installs the packed NuxPdf.Hyphenation package into a new project, as a developer does, and divides words with it:
#   - it brings NuxPdf and NuxPdf.Fonts along and nothing else, and installing gives no warning;
#   - every language it has is read, and a word is divided in a document;
#   - the assembly beside the program holds the licences of the patterns;
#   - a project with NuxPdf alone does not get it.
#   tools/test-installed-hyphenation.sh <folder holding the packages> <their version> [<framework>]
# The project is made for .NET 10, or for net11.0 when that is named, and by the SDK of that version.
# CI runs it after packing. Nothing is fetched: the packages come from that folder only.
set -uo pipefail

usage="usage: test-installed-hyphenation.sh <folder> <version> [<framework>]"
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

# project <folder> <package>: a new project with one package.
project() {
  mkdir "$work/$1"
  cat > "$work/$1/$1.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>$framework</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="$2" Version="$version" />
  </ItemGroup>
</Project>
EOF
}
project alone NuxPdf
project app NuxPdf.Hyphenation
cat > "$work/app/Program.cs" <<'EOF'
using NuxPdf;
using NuxPdf.Layout;

int read = 0;
foreach (string language in new[] { "da", "de-AT", "en-GB", "en-US", "es", "fr", "it", "nb", "nn", "no", "pl", "pt-BR" })
    if (LanguagePatterns.For(language).LettersBefore == 2) read++;

// In a column this narrow the long word is divided at its syllables with patterns, and cut after any letter without.
string Lines(bool divided)
{
    var doc = new Document { Title = "Wartungsvertrag", Language = "de-DE" };
    doc.PageSetup.Margins = new Margins(72, 250, 72, 250);
    if (divided) doc.Hyphenation.Add(LanguagePatterns.For("de"));
    doc.AddSection().AddParagraph("Die Instandhaltungsvereinbarung verlängert sich.");
    var pdf = doc.Render();
    pdf.Reproducible = true;
    return Convert.ToHexString(pdf.ToArray());
}
Console.WriteLine($"{read} languages, {(Lines(true) != Lines(false) ? "words divided" : "nothing divided")}.");
EOF
NUGET_PACKAGES=$(system "$work/packages")
export NUGET_PACKAGES

cd "$work/alone" || exit 1
dotnet restore --verbosity quiet -nodeReuse:false > "$work/log" 2>&1 || fail "NuxPdf $version could not be installed into a new project"
[ ! -e "$work/packages/nuxpdf.hyphenation" ] || fail "installing NuxPdf installed NuxPdf.Hyphenation with it"

cd "$work/app" || exit 1
dotnet restore --verbosity quiet -nodeReuse:false > "$work/log" 2>&1 || fail "NuxPdf.Hyphenation $version could not be installed into a new project"
if grep -q -i warning "$work/log"; then fail "installing the package gives a warning"; fi
installed=$(cd "$work/packages" && echo *)
[ "$installed" = "nuxpdf nuxpdf.fonts nuxpdf.hyphenation" ] || fail "installing NuxPdf.Hyphenation installed: $installed"
dotnet build --no-restore --output "$(system "$work/out")" --verbosity quiet -nodeReuse:false -p:UseSharedCompilation=false > "$work/log" 2>&1 \
  || fail "a new project with NuxPdf.Hyphenation $version could not be built"
cmp -s "$work/packages/nuxpdf/$version/lib/$framework/NuxPdf.dll" "$work/out/NuxPdf.dll" || fail "a project for $framework does not take the build of NuxPdf for it"
said=$(dotnet "$(system "$work/out/app.dll")" 2> "$work/log") || fail "the program that divides words stopped"
[ "$said" = "12 languages, words divided." ] || fail "the program that divides words said: $said"
grep -q -a "Copyright (C) 1990, 2004, 2005 Gerard D.C. Kuiken" "$work/out/NuxPdf.Hyphenation.dll" || fail "NuxPdf.Hyphenation.dll does not hold the licences of the patterns"
echo "test-installed-hyphenation.sh OK: NuxPdf.Hyphenation $version divides words in a new project for $framework, and NuxPdf alone does not bring it."
