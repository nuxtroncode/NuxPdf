#!/usr/bin/env bash
# Installs the packed NuxPdf.Fonts.MoreLanguages package into a new project, as a developer does, and writes Georgian, Armenian and Amharic with it:
#   - it brings NuxPdf and NuxPdf.Fonts along and nothing else, and installing gives no warning;
#   - the line that the warning of NuxPdf names takes the warning away, for a document and for drawn text;
#   - the assembly beside the program holds the licences of the fonts;
#   - a project with NuxPdf alone does not get it.
#   tools/test-installed-languages.sh <folder holding the packages> <their version> [<framework>]
# The project is made for .NET 10, or for net11.0 when that is named, and by the SDK of that version.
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
project app NuxPdf.Fonts.MoreLanguages
cat > "$work/app/Program.cs" <<'EOF'
using NuxPdf;
using NuxPdf.Layout;

const string Text = "ინვოისი, Հաշիվ, ደረሰኝ";
var doc = new Document { Title = "Invoice", Language = "en-GB", PdfA = PdfALevel.A2u };
doc.AddSection().AddParagraph("No. 42: " + Text);
doc.Render();
int without = doc.Warnings.Count(warning => warning.Message.Contains("Add the package NuxPdf.Fonts.MoreLanguages"));
doc.Font = PdfFontFamily.Arimo.WithFallback(LanguageFonts.All);
var pdf = PdfDocument.Open(doc.ToArray());

var drawn = new PdfDocument();
using (var g = drawn.AddPage(PageSize.A4).CreateGraphics())
    g.DrawString(Text, new PdfFont(PdfFontFamily.Arimo.Bold, 12).WithFallback(LanguageFonts.Georgian.Bold, LanguageFonts.Armenian.Bold, LanguageFonts.Ethiopic.Bold), PdfColor.Black, 72, 72);
Console.WriteLine($"{without} warnings without the fonts, {doc.Warnings.Count + drawn.Warnings.Count} with them, {pdf.Pages.Count} page.");
EOF
NUGET_PACKAGES=$(system "$work/packages")
export NUGET_PACKAGES

cd "$work/alone" || exit 1
dotnet restore --verbosity quiet -nodeReuse:false > "$work/log" 2>&1 || fail "NuxPdf $version could not be installed into a new project"
[ ! -e "$work/packages/nuxpdf.fonts.morelanguages" ] || fail "installing NuxPdf installed NuxPdf.Fonts.MoreLanguages with it"

cd "$work/app" || exit 1
dotnet restore --verbosity quiet -nodeReuse:false > "$work/log" 2>&1 || fail "NuxPdf.Fonts.MoreLanguages $version could not be installed into a new project"
if grep -q -i warning "$work/log"; then fail "installing the package gives a warning"; fi
installed=$(cd "$work/packages" && echo *)
[ "$installed" = "nuxpdf nuxpdf.fonts nuxpdf.fonts.morelanguages" ] || fail "installing NuxPdf.Fonts.MoreLanguages installed: $installed"
dotnet build --no-restore --output "$(system "$work/out")" --verbosity quiet -nodeReuse:false -p:UseSharedCompilation=false > "$work/log" 2>&1 \
  || fail "a new project with NuxPdf.Fonts.MoreLanguages $version could not be built"
cmp -s "$work/packages/nuxpdf/$version/lib/$framework/NuxPdf.dll" "$work/out/NuxPdf.dll" || fail "a project for $framework does not take the build of NuxPdf for it"
said=$(dotnet "$(system "$work/out/app.dll")" 2> "$work/log") || fail "the program that writes the three scripts stopped"
[ "$said" = "3 warnings without the fonts, 0 with them, 1 page." ] || fail "the program that writes the three scripts said: $said"
for script in georgian armenian ethiopic; do
  grep -q -a "Copyright 2022 The Noto Project Authors (https://github.com/notofonts/$script)" "$work/out/NuxPdf.Fonts.MoreLanguages.dll" || fail "NuxPdf.Fonts.MoreLanguages.dll does not hold the licence of the font for $script"
done
echo "test-installed-languages.sh OK: NuxPdf.Fonts.MoreLanguages $version writes Georgian, Armenian and Amharic in a new project for $framework, and NuxPdf alone does not bring it."
