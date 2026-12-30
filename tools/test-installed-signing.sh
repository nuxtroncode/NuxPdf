#!/usr/bin/env bash
# Installs the packed NuxPdf.Signing package into a new project, as a developer does, and signs with it:
#   - it brings NuxPdf, NuxPdf.Fonts and Microsoft's package along, and installing gives no warning;
#   - a document is signed, and a second signature is added without a change to the bytes of the first;
#   - the check of signatures finds nothing against the file, and finds a byte that was changed.
#   tools/test-installed-signing.sh <folder holding the packages> <their version> [<framework>]
# The project is made for .NET 10, or for net11.0 when that is named, and by the SDK of that version.
# CI runs it after packing. Nothing is fetched: the packages NuxPdf come from that folder only, and Microsoft's from the
# packages folder of this machine, where building the repository has put it.
set -uo pipefail

usage="usage: test-installed-signing.sh <folder> <version> [<framework>]"
packages=$(cd "${1:?$usage}" && pwd)
version=${2:?$usage}
framework=${3:-net10.0}
export DOTNET_NOLOGO=true DOTNET_CLI_TELEMETRY_OPTOUT=true

work=$(mktemp -d)
trap 'cd /; rm -rf "${work:?}"' EXIT
fail() { if [ -f "$work/log" ]; then cat "$work/log" >&2; fi; echo "FAIL: $*" >&2; exit 1; }
system() { if command -v cygpath > /dev/null; then cygpath -w "$1"; else echo "$1"; fi; }

here=$(dotnet nuget locals global-packages --list)
here=${here#global-packages: }
mkdir "$work/app"
cat > "$work/nuget.config" <<EOF
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="packed" value="$(system "$packages")" />
    <add key="here" value="$here" />
  </packageSources>
  <packageSourceMapping>
    <clear />
    <packageSource key="packed"><package pattern="NuxPdf*" /></packageSource>
    <packageSource key="here"><package pattern="System.Security.Cryptography.Pkcs" /></packageSource>
  </packageSourceMapping>
  <fallbackPackageFolders>
    <clear />
  </fallbackPackageFolders>
</configuration>
EOF
echo "{ \"sdk\": { \"version\": \"${framework#net}.100\", \"rollForward\": \"latestMinor\" } }" > "$work/global.json"
cat > "$work/app/app.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>$framework</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="NuxPdf.Signing" Version="$version" />
  </ItemGroup>
</Project>
EOF
cat > "$work/app/Program.cs" <<'EOF'
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using NuxPdf.Layout;
using NuxPdf.Signing;

using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
using var certificate = new CertificateRequest("CN=Anna Example", key, HashAlgorithmName.SHA256)
    .CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
var doc = new Document();
doc.AddSection().AddParagraph("To be signed");
byte[] once = new PdfSigner(certificate) { Box = new PdfSignatureBox(0, new(72, 200, 200, 60)) }.Sign(doc.Render().ToArray());
byte[] twice = new PdfSigner(certificate).Sign(once);
Console.WriteLine(twice.AsSpan().StartsWith(once) && twice.Length > once.Length ? "Signed twice." : "The first signature was changed.");
var checker = new PdfSignatureChecker([certificate]) { AcceptUnknownRevocation = true };
var report = checker.Check(twice);
twice[once.Length / 2] ^= 1;
Console.WriteLine(report.Problems.Count == 0 && report.Signatures.Count == 2 && checker.Check(twice).Problems.Count > 0 ? "Checked." : "The check is wrong: " + string.Join(" ", report.Problems));
EOF
cd "$work/app" || exit 1
NUGET_PACKAGES=$(system "$work/packages")
export NUGET_PACKAGES
dotnet restore --verbosity quiet -nodeReuse:false > "$work/log" 2>&1 || fail "NuxPdf.Signing $version could not be installed into a new project"
if grep -q -i warning "$work/log"; then fail "installing the package gives a warning"; fi
for id in nuxpdf nuxpdf.fonts nuxpdf.signing; do
  [ -d "$work/packages/$id/$version" ] || fail "installing NuxPdf.Signing did not install $id $version"
done
dotnet build --no-restore --output "$(system "$work/out")" --verbosity quiet -nodeReuse:false -p:UseSharedCompilation=false > "$work/log" 2>&1 \
  || fail "a new project with NuxPdf.Signing $version could not be built"
cmp -s "$work/packages/nuxpdf/$version/lib/$framework/NuxPdf.dll" "$work/out/NuxPdf.dll" || fail "a project for $framework does not take the build of NuxPdf for it"
said=$(dotnet "$(system "$work/out/app.dll")" 2> "$work/log") || fail "the program that signs stopped"
[ "$(echo "$said" | tr -d '\r' | tr '\n' ' ')" = "Signed twice. Checked. " ] || fail "the program that signs said: $said"
echo "test-installed-signing.sh OK: NuxPdf.Signing $version signs and checks in a new project for $framework."
