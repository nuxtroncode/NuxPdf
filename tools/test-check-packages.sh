#!/usr/bin/env bash
# Tests tools/check-packages.sh: it has to accept the packages CI has just packed, and refuse the
# mistakes and the changes a release must not go out with, each for the reason that is the mistake.
#   tools/test-check-packages.sh <folder holding the packages> <their version> <the commit they were built from> <the repository they were built in>
# CI runs it after packing. The packages have to come from a CI build, or from one made with
# -p:ContinuousIntegrationBuild=true, and the build output has to be in the repository still.
# It needs unzip, and perl with the modules perl brings for zip files, to change what a package
# holds and says about itself. Every case runs on every machine: where perl or a module is
# missing, the test fails and says so.
#
# One change the check cannot see when it has the packages only: a file in a package that was
# replaced by another of the same name. With --repository it compares each with what the build
# made, which is a case here; the publish workflow compares the files with those of the run
# that built them.
set -uo pipefail

here=$(cd "$(dirname "$0")" && pwd)
usage="usage: test-check-packages.sh <folder> <version> <commit> <repository>"
good=${1:?$usage}
version=${2:?$usage}
commit=${3:?$usage}
repository=${4:?$usage}
other_commit=0123456789abcdef0123456789abcdef01234567

work=$(mktemp -d)
trap 'rm -rf "${work:?}"' EXIT
failed=0
cases=0
problem() { echo "FAIL: $*" >&2; failed=1; }

if ! perl -MIO::Uncompress::Unzip -MIO::Compress::Zip -e 1 2> /dev/null; then
  echo "FAIL: this test needs perl with IO::Uncompress::Unzip and IO::Compress::Zip, to change the packages it tests with. No case was run." >&2
  exit 1
fi

# tools/change-package.pl writes a package again with one change. test-installed-package.sh's
# self-test uses it too.

check() { bash "$here/check-packages.sh" "$@" > "$work/output" 2> "$work/errors"; }

# accepted <what is tested> <arguments of check-packages.sh>...
accepted() {
  local what=$1; shift
  cases=$((cases + 1))
  check "$@" || problem "$what: refused. It said: $(cat "$work/errors")"
}

# refused <what is tested> <words the reason must contain> <arguments of check-packages.sh>...
refused() {
  local what=$1 reason=$2; shift 2
  cases=$((cases + 1))
  if check "$@"; then problem "$what: accepted"; return; fi
  grep -q -F -- "$reason" "$work/errors" \
    || problem "$what: refused, but not because '$reason'. It said: $(cat "$work/errors")"
}

# A fresh copy of the good packages, to break in one way. Prints its folder.
copy() {
  rm -rf "${work:?}/copy"
  mkdir "$work/copy"
  cp "$good"/*.nupkg "$good"/*.snupkg "$work/copy/"
  echo "$work/copy"
}

# change <package> <operation> ...: writes a package again with one change; see change-package.pl.
change() {
  perl "$here/change-package.pl" "$@" 2> "$work/change-errors" \
    || problem "the test could not change $(basename "$1") ($2 $3): $(cat "$work/change-errors")"
}

# edit <folder> <package file> <package id> <sed expression>: changes the .nuspec inside a package.
edit() {
  local folder=$1 file=$2 id=$3 expression=$4
  unzip -p "$folder/$file" "$id.nuspec" > "$work/before"
  sed "$expression" "$work/before" > "$work/after"
  if cmp -s "$work/before" "$work/after"; then problem "the test could not change $id.nuspec in $file with $expression"; fi
  change "$folder/$file" replace "$id.nuspec" "$work/after"
}

ids=()
while read -r id; do ids+=("$id"); done < "$here/packages.txt"
files=()
for id in "${ids[@]}"; do files+=("$id.$version.nupkg" "$id.$version.snupkg"); done
id_of() { echo "${1%".$version."*}"; }
core="NuxPdf.$version.nupkg"
fonts="NuxPdf.Fonts.$version.nupkg"
signing="NuxPdf.Signing.$version.nupkg"
hyphenation="NuxPdf.Hyphenation.$version.nupkg"
georgian="NuxPdf.Fonts.Georgian.$version.nupkg"
languages=(Georgian Armenian Amharic) # the packages with the fonts of one language
frameworks=(net10.0 net11.0) # the builds NuxPdf holds; the others hold the first
all=(--version "$version" --commit "$commit" --repository "$repository")
: > "$work/empty"
echo "not what the build made" > "$work/evil"

accepted "the packages as packed" "$good" "${all[@]}"
accepted "the packages as packed, with nothing expected of them" "$good"

# Writing a package again without changing it must not be what makes the cases below fail.
broken=$(copy)
for file in "${files[@]}"; do
  unzip -p "$broken/$file" "$(id_of "$file").nuspec" > "$work/same"
  change "$broken/$file" replace "$(id_of "$file").nuspec" "$work/same"
done
accepted "the packages written again by the test, unchanged" "$broken" "${all[@]}"

refused "a version other than the tag's" "expected '9.9.9'" "$good" --version 9.9.9
refused "a commit other than the tagged one" "records the commit '$commit', expected '$other_commit'" "$good" --commit "$other_commit"
refused "a commit hash cut short" "the full hash of a commit" "$good" --commit "${commit:0:7}"
refused "an argument that does not exist" "unknown argument" "$good" --tag "v$version"
refused "--version with nothing after it" "--version needs a version" "$good" --version
refused "a repository that is not there" "there is no folder" "$good" --repository "$work/nowhere"

for id in "${ids[@]}"; do
  broken=$(copy)
  rm "${broken:?}/${id:?}.${version:?}.snupkg"
  refused "$id without its symbols package" "the $id package has no symbols package" "$broken" --version "$version"
done

# The folder is what gets published: nothing may lie beside the packages.
broken=$(copy)
cp "$broken/$core" "$broken/NuxPdf.9.9.9.nupkg"
refused "a package of another version left in the folder" "expected one NuxPdf package" "$broken"

broken=$(copy)
rm "${broken:?}/$signing"
refused "a folder without the package that signs" "expected one NuxPdf.Signing package" "$broken"

broken=$(copy)
rm "${broken:?}/$hyphenation"
refused "a folder without the package of patterns" "expected one NuxPdf.Hyphenation package" "$broken"

for language in "${languages[@]}"; do
  broken=$(copy)
  rm "${broken:?}/NuxPdf.Fonts.$language.$version.nupkg"
  refused "a folder without the package with the font for $language" "expected one NuxPdf.Fonts.$language package" "$broken"
done

broken=$(copy)
cp "$broken/NuxPdf.Fonts.$version.snupkg" "$broken/NuxPdf.Fonts.9.9.9.snupkg"
refused "a symbols package of another version left in the folder" "NuxPdf.Fonts.9.9.9.snupkg does not belong" "$broken"

broken=$(copy)
cp "$broken/$core" "$broken/Other.1.0.0.nupkg"
refused "a package with another name left in the folder" "Other.1.0.0.nupkg does not belong" "$broken"

broken=$(copy)
cp "$broken/NuxPdf.$version.snupkg" "$broken/Other.1.0.0.snupkg"
refused "a symbols package with another name left in the folder" "Other.1.0.0.snupkg does not belong" "$broken"

broken=$(copy)
echo "notes" > "$broken/notes.txt"
refused "a file that is no package left in the folder" "notes.txt does not belong" "$broken"

broken=$(copy)
echo "hidden" > "$broken/.hidden.nupkg"
refused "a hidden file left in the folder" ".hidden.nupkg does not belong" "$broken"

broken=$(copy)
mkdir "$broken/more"
refused "a folder left in the folder" "more does not belong" "$broken"

broken=$(copy)
mv "$broken/$core" "$broken/NuxPdf.9.9.9.nupkg"
refused "a file name that gives another version than the package" "its name must be $core" "$broken"

# What a package holds: the files of its kind, each by its exact name, and no other. NuGet puts
# every file under lib/ into the project that installs the package.
for file in "${files[@]}"; do
  for framework in "${frameworks[@]}"; do
    broken=$(copy)
    change "$broken/$file" add "lib/$framework/Evil.dll" "$work/evil"
    refused "$file with one more assembly for $framework" "$file holds 'lib/$framework/Evil.dll', which does not belong" "$broken" --version "$version"
  done
done

# Both builds, each in its own folder, and the fonts once.
for framework in "${frameworks[@]}"; do
  for name in NuxPdf.dll NuxPdf.xml; do
    broken=$(copy)
    change "$broken/$core" remove "lib/$framework/$name"
    refused "a package without $name for $framework" "$core has no lib/$framework/$name" "$broken" --version "$version"
  done
  broken=$(copy)
  change "$broken/NuxPdf.$version.snupkg" remove "lib/$framework/NuxPdf.pdb"
  refused "a symbols package without the symbols for $framework" "NuxPdf.$version.snupkg has no lib/$framework/NuxPdf.pdb" "$broken" --version "$version"
  for other in "${frameworks[@]}"; do
    [ "$other" = "$framework" ] && continue
    broken=$(copy)
    unzip -p "$broken/$core" "lib/$other/NuxPdf.dll" > "$work/other"
    change "$broken/$core" replace "lib/$framework/NuxPdf.dll" "$work/other"
    refused "the build for $other in the folder for $framework" "lib/$framework/NuxPdf.dll in $core was not built for $framework" "$broken" --version "$version"
  done
done
broken=$(copy)
unzip -p "$broken/$fonts" lib/net10.0/NuxPdf.Fonts.dll > "$work/other"
change "$broken/$fonts" add lib/net11.0/NuxPdf.Fonts.dll "$work/other"
refused "the fonts package with the font files twice" "$fonts holds 'lib/net11.0/NuxPdf.Fonts.dll', which does not belong" "$broken" --version "$version"

# more <what is tested> <name of the file that is put into the NuxPdf package>
more() {
  broken=$(copy)
  change "$broken/$core" add "$2" "${3:-$work/evil}"
  refused "$1" "$core holds '$2', which does not belong" "$broken" --version "$version"
}
more "a folder for another framework" lib/netstandard2.0/ "$work/empty"
more "an assembly for another framework" lib/netstandard2.0/NuxPdf.dll
more "a file whose name leads out of the folder a package is unpacked to" ../evil.txt
more "a file whose name starts at the root of the disk" /abs/evil.txt
more "a file whose name is written with backslashes" 'lib\net10.0\Evil.dll'
more "a second description, in a folder" sub/NuxPdf.nuspec
more "a second description, with its name in another case" nuxpdf.nuspec
more "a font file beside the assembly" lib/net10.0/Arimo-Regular.ttf
more "a script that NuGet would hand to the build" build/NuxPdf.targets

broken=$(copy)
unzip -p "$broken/$core" NuxPdf.nuspec > "$work/same"
change "$broken/$core" add NuxPdf.nuspec "$work/same"
refused "a package that holds its description twice" "$core holds 'NuxPdf.nuspec' more than once" "$broken" --version "$version"

broken=$(copy)
unzip -p "$broken/$core" NuxPdf.nuspec > "$work/same"
change "$broken/$core" replace NuxPdf.nuspec "$work/same" Other.nuspec
refused "a package whose description has another package's name" "$core holds 'Other.nuspec', which does not belong" "$broken"

broken=$(copy)
change "$broken/$core" remove README.md
refused "a package without its readme" "$core has no README.md" "$broken" --version "$version"

broken=$(copy)
change "$broken/$fonts" remove licenses/OFL-Tinos.txt
refused "the fonts package without one of its licence texts" "$fonts has no licenses/OFL-Tinos.txt" "$broken" --version "$version"

broken=$(copy)
change "$broken/NuxPdf.Fonts.$version.snupkg" remove lib/net10.0/NuxPdf.Fonts.pdb
refused "the fonts' symbols package without symbols" "NuxPdf.Fonts.$version.snupkg has no lib/net10.0/NuxPdf.Fonts.pdb" "$broken" --version "$version"

# The one file whose name NuGet chooses, the package's properties: a package has it once, and
# nothing else lies in its folder.
properties=$(unzip -Z1 "$good/$core" | grep '\.psmdcp$')
more "a file beside the package's properties" "${properties%/*}/evil.txt"

broken=$(copy)
change "$broken/$core" add "${properties%/*}/0123456789abcdef0123456789abcdef.psmdcp" "$work/evil"
refused "a package with its properties twice" "$core holds 2 .psmdcp files, expected 1" "$broken" --version "$version"

broken=$(copy)
change "$broken/$core" remove "$properties"
refused "a package without its properties" "$core holds 0 .psmdcp files, expected 1" "$broken" --version "$version"

# The guide. The NuxPdf package holds every page of docs/guide, each under its own name, and
# AGENTS.md at its root, which says where the guide is. No other package holds either.
pages=$(unzip -Z1 "$good/$core" | grep '^docs/guide/')

for page in tables index ai-assistants; do
  broken=$(copy)
  change "$broken/$core" remove "docs/guide/$page.md"
  refused "the guide without its page $page" "$core has no docs/guide/$page.md" "$broken" --version "$version"
done

broken=$(copy)
for page in $pages; do change "$broken/$core" remove "$page"; done
refused "a package without the guide" "$core has no docs/guide/" "$broken" --version "$version"
change "$broken/$core" remove AGENTS.md
refused "a package as it was before it held the guide" "$core has no AGENTS.md" "$broken" --version "$version"

broken=$(copy)
change "$broken/$core" remove AGENTS.md
refused "a package without the file that says where the guide is" "$core has no AGENTS.md" "$broken" --version "$version"

for name in docs/AGENTS.md docs/guide/AGENTS.md agents.md; do
  broken=$(copy)
  unzip -p "$broken/$core" AGENTS.md > "$work/same"
  change "$broken/$core" replace AGENTS.md "$work/same" "$name"
  refused "AGENTS.md moved to $name" "$core holds '$name', which does not belong" "$broken" --version "$version"
done

# The skill for AI assistants. It is found under this name only: in a folder that has the name of the skill.
broken=$(copy)
change "$broken/$core" remove skills/nuxpdf/SKILL.md
refused "a package without the skill" "$core has no skills/nuxpdf/SKILL.md" "$broken" --version "$version"

for name in skills/SKILL.md skills/nuxpdf/skill.md content/skills/nuxpdf/SKILL.md; do
  broken=$(copy)
  unzip -p "$broken/$core" skills/nuxpdf/SKILL.md > "$work/same"
  change "$broken/$core" replace skills/nuxpdf/SKILL.md "$work/same" "$name"
  refused "the skill moved to $name" "$core holds '$name', which does not belong" "$broken" --version "$version"
done

# The notices of others whose data is in the assembly: Adobe's and Unicode's terms ask that theirs stays with it.
broken=$(copy)
change "$broken/$core" remove THIRD-PARTY-NOTICES.md
refused "a package without the notices of others" "$core has no THIRD-PARTY-NOTICES.md" "$broken" --version "$version"

# Each package has the MIT licence and the icon, and NuxPdf.dll holds the licence and the notices itself.
for file in "$core" "$fonts"; do
  for name in LICENSE nux-pdf-icon-128.png; do
    broken=$(copy)
    change "$broken/$file" remove "$name"
    refused "$file without $name" "$file has no $name" "$broken" --version "$version"
  done
done
for name in LICENSE THIRD-PARTY-NOTICES.md; do
  broken=$(copy)
  unzip -p "$broken/$core" "$name" > "$work/changed"
  echo "one more line" >> "$work/changed"
  change "$broken/$core" replace "$name" "$work/changed"
  refused "$name with other words than in the assembly" "NuxPdf.dll for net10.0 does not hold $name as it is in $core" "$broken" --version "$version"
done

broken=$(copy)
change "$broken/$core" replace LICENSE "$work/empty"
refused "a package with an empty licence" "$core holds an empty LICENSE" "$broken" --version "$version"

broken=$(copy)
change "$broken/$fonts" replace LICENSE "$work/evil"
refused "the fonts package with another licence text" "LICENSE in $fonts is not the one in $core" "$broken" --version "$version"

broken=$(copy)
change "$broken/$signing" replace LICENSE "$work/evil"
refused "the package that signs with another licence text" "LICENSE in $signing is not the one in $core" "$broken" --version "$version"

# The package of patterns: a notice for each file, and one licence file with the licence of the code and every notice.
broken=$(copy)
change "$broken/$hyphenation" remove licenses/hyph-pt.txt
refused "the package of patterns without a notice" "$hyphenation has no licenses/hyph-pt.txt" "$broken" --version "$version"
more_in_patterns() { broken=$(copy); change "$broken/$hyphenation" add "$1" "$work/evil"; refused "$1 in the package of patterns" "$hyphenation holds '$1', which does not belong" "$broken" --version "$version"; }
more_in_patterns licenses/hyph-sv.txt
more_in_patterns THIRD-PARTY-NOTICES.md
broken=$(copy)
unzip -p "$broken/$core" LICENSE > "$work/changed"
change "$broken/$hyphenation" replace LICENSE "$work/changed"
refused "the package of patterns with the licence of the code alone" "LICENSE in $hyphenation does not hold licenses/hyph-da.txt" "$broken" --version "$version"
change "$broken/$hyphenation" replace LICENSE "$work/evil"
refused "the package of patterns without the licence of the code" "LICENSE in $hyphenation does not hold the one in $core" "$broken" --version "$version"
broken=$(copy)
unzip -p "$broken/$hyphenation" LICENSE > "$work/changed"
echo "one more line" >> "$work/changed"
change "$broken/$hyphenation" replace LICENSE "$work/changed"
refused "the package of patterns with another licence file than in its assembly" "NuxPdf.Hyphenation.dll does not hold LICENSE as it is in $hyphenation" "$broken" --version "$version"
broken=$(copy)
edit "$broken" "$hyphenation" NuxPdf.Hyphenation 's|<license type="file">[^<]*</license>|<license type="expression">MIT</license>|'
refused "the package of patterns under MIT alone" "the NuxPdf.Hyphenation package must give its licences as the file LICENSE" "$broken"

# A package with the fonts of one language: the licence text of its family and of no other, and the same text in its assembly.
broken=$(copy)
change "$broken/$georgian" remove licenses/OFL-NotoSansGeorgian.txt
refused "a font package without the licence of its font" "$georgian has no licenses/OFL-NotoSansGeorgian.txt" "$broken" --version "$version"
broken=$(copy)
change "$broken/$georgian" add licenses/OFL-NotoSansArmenian.txt "$work/evil"
refused "a font package with the licence of another one" "$georgian holds 'licenses/OFL-NotoSansArmenian.txt', which does not belong" "$broken" --version "$version"
broken=$(copy)
change "$broken/$georgian" replace licenses/OFL-NotoSansGeorgian.txt "$work/evil"
refused "a font package with another licence than in its assembly" "NuxPdf.Fonts.Georgian.dll does not hold licenses/OFL-NotoSansGeorgian.txt" "$broken" --version "$version"
broken=$(copy)
change "$broken/$georgian" replace LICENSE "$work/evil"
refused "a font package with another licence of the code" "LICENSE in $georgian is not the one in $core" "$broken" --version "$version"
for language in "${languages[@]}"; do
  broken=$(copy)
  edit "$broken" "NuxPdf.Fonts.$language.$version.nupkg" "NuxPdf.Fonts.$language" 's|<license type="expression">[^<]*</license>|<license type="expression">MIT</license>|'
  refused "the font package for $language under MIT alone" "the NuxPdf.Fonts.$language package must be licensed 'OFL-1.1 AND MIT'" "$broken"
done

# Who made the packages, and whose they are.
for id in "${ids[@]}"; do
  broken=$(copy)
  edit "$broken" "$id.$version.nupkg" "$id" 's|<authors>[^<]*</authors>|<authors>Somebody</authors>|'
  refused "$id by another author" "the author is 'Somebody', expected 'Nuxtron'" "$broken" --version "$version"
  broken=$(copy)
  edit "$broken" "$id.$version.nupkg" "$id" 's|2026 Nuxtron|2026 Somebody|'
  refused "$id with another copyright" "expected 'Copyright (c) 2026 Nuxtron'" "$broken" --version "$version"
  broken=$(copy)
  edit "$broken" "$id.$version.nupkg" "$id" 's|<icon>[^<]*</icon>|<icon>README.md</icon>|'
  refused "$id with another file as its icon" "the icon is 'README.md', expected 'nux-pdf-icon-128.png'" "$broken" --version "$version"
done

broken=$(copy)
unzip -p "$broken/$core" docs/guide/tables.md > "$work/same"
change "$broken/$core" add docs/guide/tables.md "$work/same"
refused "a page twice" "$core holds 'docs/guide/tables.md' more than once" "$broken" --version "$version"

unzip -p "$good/$core" docs/guide/tables.md > "$work/page"
more "a page the guide does not have" docs/guide/more.md "$work/page"
more "a page in a folder of the guide" docs/guide/more/tables.md "$work/page"
more "a page beside the guide's folder" docs/tables.md "$work/page"
more "a page outside docs" guide/tables.md "$work/page"
more "a page at the root" tables.md "$work/page"
more "a page whose folder is written in another case" Docs/Guide/tables.md "$work/page"
more "a page whose name is written in another case" docs/guide/Tables.MD "$work/page"
more "a picture in the guide" docs/guide/picture.png
more "a file in the guide that is no page" docs/guide/notes.txt
more "a web page in the guide" docs/guide/index.html
more "the guide's folder as an entry of its own" docs/guide/ "$work/empty"
# NuGet copies what lies under these names into the project that installs the package, or runs it
# in that project's build. The guide lies in the package's own folder only.
more "a page as content" content/docs/guide/index.md "$work/page"
more "a page as a content file" contentFiles/any/any/docs/guide/index.md "$work/page"
more "AGENTS.md as content" content/AGENTS.md
more "a script NuGet would hand to the builds of projects further on" buildTransitive/NuxPdf.targets

broken=$(copy)
edit "$broken" "$core" NuxPdf 's|</metadata>|<contentFiles><files include="**/*.md" buildAction="Content" /></contentFiles></metadata>|'
refused "a list of content files in the description" "<metadata> holds <contentFiles>, which does not belong" "$broken"

for file in "$fonts" "$signing" "NuxPdf.$version.snupkg" "NuxPdf.Fonts.$version.snupkg"; do
  for name in docs/guide/index.md AGENTS.md; do
    broken=$(copy)
    change "$broken/$file" add "$name" "$work/page"
    refused "$name in $file" "$file holds '$name', which does not belong" "$broken" --version "$version"
  done
done

# With the repository, a page is the repository's page, byte for byte. Three changes that leave a
# page looking the same in a list of the package: one letter, the line ends, and another page's text.
# perl changes the bytes as they are. Under Git Bash, sed and grep drop the \r of a line end.
rewrite() { perl -0777 -e 'binmode STDIN; binmode STDOUT; $_ = <STDIN>; '"$1"'; print' < "$work/page" > "$work/changed"; }
broken=$(copy)
rewrite 's/NuxPdf/NuxPdg/'
[ "$(wc -c < "$work/changed")" -eq "$(wc -c < "$work/page")" ] && ! cmp -s "$work/page" "$work/changed" \
  || problem "the test could not change one letter of docs/guide/tables.md"
change "$broken/$core" replace docs/guide/tables.md "$work/changed"
refused "a page with one letter changed" "docs/guide/tables.md in $core is not the file the build made" "$broken" "${all[@]}"
accepted "the same, when the check has the packages only and nothing to compare with" "$broken" --version "$version"

broken=$(copy)
rewrite 's/\r\n/\n/g or s/\n/\r\n/g'
[ "$(wc -l < "$work/changed")" -eq "$(wc -l < "$work/page")" ] && ! cmp -s "$work/page" "$work/changed" \
  || problem "the test could not change the line ends of docs/guide/tables.md"
change "$broken/$core" replace docs/guide/tables.md "$work/changed"
refused "a page with other line ends than the repository's file" "docs/guide/tables.md in $core is not the file the build made" "$broken" "${all[@]}"

broken=$(copy)
unzip -p "$broken/$core" docs/guide/fonts.md > "$work/changed"
change "$broken/$core" replace docs/guide/tables.md "$work/changed"
refused "a page with the text of another page" "docs/guide/tables.md in $core is not the file the build made" "$broken" "${all[@]}"

# The other way round, in a copy of what the check reads in the repository: what lies in docs/guide
# there is in the package, and what the package holds is there.
copy_of_repository() {
  rm -rf "${work:?}/repository"
  mkdir -p "$work/repository/docs" "$work/repository/src/NuxPdf/bin/Release" "$work/repository/src/NuxPdf.Fonts/bin/Release" "$work/repository/src/NuxPdf.Fonts/fonts" \
    "$work/repository/src/NuxPdf.Signing/bin/Release" "$work/repository/src/NuxPdf.Hyphenation/bin/Release" "$work/repository/src/NuxPdf.Hyphenation/patterns"
  cp "$repository/README.md" "$repository/THIRD-PARTY-NOTICES.md" "$repository/LICENSE" "$work/repository/"
  cp "$repository/src/nux-pdf-icon-128.png" "$work/repository/src/"
  cp -r "$repository/docs/guide" "$repository/docs/package" "$work/repository/docs/"
  for framework in "${frameworks[@]}"; do cp -r "$repository/src/NuxPdf/bin/Release/$framework" "$work/repository/src/NuxPdf/bin/Release/"; done
  cp -r "$repository/src/NuxPdf.Fonts/bin/Release/net10.0" "$work/repository/src/NuxPdf.Fonts/bin/Release/"
  cp -r "$repository/src/NuxPdf.Fonts/fonts/licenses" "$work/repository/src/NuxPdf.Fonts/fonts/"
  cp "$repository/src/NuxPdf.Fonts/README.md" "$work/repository/src/NuxPdf.Fonts/"
  cp -r "$repository/src/NuxPdf.Signing/bin/Release/net10.0" "$work/repository/src/NuxPdf.Signing/bin/Release/"
  cp "$repository/src/NuxPdf.Signing/README.md" "$work/repository/src/NuxPdf.Signing/"
  cp -r "$repository/src/NuxPdf.Hyphenation/bin/Release/net10.0" "$work/repository/src/NuxPdf.Hyphenation/bin/Release/"
  cp -r "$repository/src/NuxPdf.Hyphenation/patterns/licenses" "$work/repository/src/NuxPdf.Hyphenation/patterns/"
  cp "$repository/src/NuxPdf.Hyphenation/README.md" "$repository/src/NuxPdf.Hyphenation/LICENSE" "$work/repository/src/NuxPdf.Hyphenation/"
  for language in "${languages[@]}"; do
    mkdir -p "$work/repository/src/NuxPdf.Fonts.$language/bin/Release" "$work/repository/src/NuxPdf.Fonts.$language/fonts"
    cp -r "$repository/src/NuxPdf.Fonts.$language/bin/Release/net10.0" "$work/repository/src/NuxPdf.Fonts.$language/bin/Release/"
    cp -r "$repository/src/NuxPdf.Fonts.$language/fonts/licenses" "$work/repository/src/NuxPdf.Fonts.$language/fonts/"
    cp "$repository/src/NuxPdf.Fonts.$language/README.md" "$work/repository/src/NuxPdf.Fonts.$language/"
  done
  echo "$work/repository"
}
elsewhere=$(copy_of_repository)
accepted "the packages, held against a copy of what the check reads in the repository" "$good" --version "$version" --repository "$elsewhere"

cp "$work/page" "$elsewhere/docs/guide/more.md"
refused "a page in the repository that the package does not hold" "docs/guide in the repository holds 'more.md', and $core has no docs/guide/more.md" "$good" --repository "$elsewhere"

elsewhere=$(copy_of_repository)
echo "a picture" > "$elsewhere/docs/guide/picture.png"
refused "a file in the repository's guide that is no page" "docs/guide in the repository holds 'picture.png'" "$good" --repository "$elsewhere"

elsewhere=$(copy_of_repository)
mkdir "$elsewhere/docs/guide/more"
refused "a folder in the repository's guide" "docs/guide in the repository holds 'more'" "$good" --repository "$elsewhere"

elsewhere=$(copy_of_repository)
rm "${elsewhere:?}/docs/guide/tables.md"
refused "a page in the package that the repository does not have" "docs/guide/tables.md in $core cannot be compared" "$good" --repository "$elsewhere"

elsewhere=$(copy_of_repository)
rm "${elsewhere:?}/docs/package/AGENTS.md"
refused "AGENTS.md in the package and not where the repository keeps it" "AGENTS.md in $core cannot be compared" "$good" --repository "$elsewhere"

# With the repository the packages were built in: each file is the one the build made.
for entry in "$core lib/net10.0/NuxPdf.dll" "$core lib/net11.0/NuxPdf.dll" "$core lib/net10.0/NuxPdf.xml" "$core lib/net11.0/NuxPdf.xml" "$core README.md" \
  "$core AGENTS.md" "$core skills/nuxpdf/SKILL.md" "$core THIRD-PARTY-NOTICES.md" "$core LICENSE" "$core nux-pdf-icon-128.png" "$core docs/guide/index.md" "$core docs/guide/ai-assistants.md" \
  "NuxPdf.$version.snupkg lib/net10.0/NuxPdf.pdb" "NuxPdf.$version.snupkg lib/net11.0/NuxPdf.pdb" "$fonts lib/net10.0/NuxPdf.Fonts.dll" \
  "$fonts licenses/OFL-Arimo.txt" "$fonts README.md" "$fonts LICENSE" "$fonts nux-pdf-icon-128.png" "NuxPdf.Fonts.$version.snupkg lib/net10.0/NuxPdf.Fonts.pdb" \
  "$signing lib/net10.0/NuxPdf.Signing.dll" "$signing lib/net10.0/NuxPdf.Signing.xml" "$signing README.md" "NuxPdf.Signing.$version.snupkg lib/net10.0/NuxPdf.Signing.pdb" \
  "$hyphenation lib/net10.0/NuxPdf.Hyphenation.dll" "$hyphenation lib/net10.0/NuxPdf.Hyphenation.xml" "$hyphenation README.md" "$hyphenation LICENSE" "$hyphenation licenses/hyph-de-1996.txt" \
  "NuxPdf.Hyphenation.$version.snupkg lib/net10.0/NuxPdf.Hyphenation.pdb" \
  "$georgian lib/net10.0/NuxPdf.Fonts.Georgian.dll" "$georgian lib/net10.0/NuxPdf.Fonts.Georgian.xml" "$georgian README.md" "$georgian LICENSE" "$georgian licenses/OFL-NotoSansGeorgian.txt" \
  "NuxPdf.Fonts.Georgian.$version.snupkg lib/net10.0/NuxPdf.Fonts.Georgian.pdb"; do
  file=${entry%% *}
  name=${entry#* }
  broken=$(copy)
  unzip -p "$broken/$file" "$name" > "$work/changed"
  printf 'x' >> "$work/changed"
  change "$broken/$file" replace "$name" "$work/changed"
  refused "$name in $file, changed after the build" "$name in $file is not the file the build made" "$broken" "${all[@]}"
done

# The documentation file describes what a program can use, all of it and nothing else. Each change is
# made in the text of the file, so that the case does not lean on what wrote it.
# documented <perl expression>: prints a folder with the packages, the documentation file of $framework changed.
documented() {
  local folder; folder=$(copy)
  unzip -p "$folder/$core" "lib/$framework/NuxPdf.xml" > "$work/before"
  perl -0pe "$1" "$work/before" > "$work/after"
  if cmp -s "$work/before" "$work/after"; then problem "the test could not change NuxPdf.xml with $1"; fi
  change "$folder/$core" replace "lib/$framework/NuxPdf.xml" "$work/after"
  echo "$folder"
}
for framework in "${frameworks[@]}"; do
  described="lib/$framework/NuxPdf.xml in $core"
  broken=$(documented 's|(<members>)|$1<member name="P:NuxPdf.PdfFontFace.CapHeight"><summary>x</summary></member>|')
  refused "an internal member of a public class in the documentation file" \
    "$described describes what a program cannot use: P:NuxPdf.PdfFontFace.CapHeight" "$broken" --version "$version"
  broken=$(documented 's|(<members>)|$1<member name="T:NuxPdf.ChunkedBuffer"><summary>x</summary></member>|')
  refused "an internal class in the documentation file" \
    "$described describes what a program cannot use: T:NuxPdf.ChunkedBuffer" "$broken" --version "$version"
  broken=$(documented 's|<member name="M:NuxPdf\.PdfDocument\.Open\(System\.String,System\.String\)">.*?</member>||s')
  refused "a public method without its description" \
    "$described has no description of what a program can use: M:NuxPdf.PdfDocument.Open(System.String,System.String)" "$broken" --version "$version"
  broken=$(documented 's|<member name="T:NuxPdf\.PdfPage">.*?</member>||s')
  refused "a public class without its description" \
    "$described has no description of what a program can use: T:NuxPdf.PdfPage" "$broken" --version "$version"
  broken=$(documented 's|(<member name="T:NuxPdf\.PdfPage">.*?</member>)|$1$1|s')
  refused "a public class described twice" "$described describes more than once: T:NuxPdf.PdfPage" "$broken" --version "$version"
  broken=$(documented 's|(<member name="T:NuxPdf\.PdfPage">)|$1<see cref="P:NuxPdf.PdfFontFace.CapHeight" />|')
  refused "a description that refers to an internal member" \
    "$described refers to what a program cannot use: P:NuxPdf.PdfFontFace.CapHeight in the description of T:NuxPdf.PdfPage" "$broken" --version "$version"
  broken=$(documented 's|</doc>||')
  refused "a documentation file that is not XML" "$described cannot be compared with the assembly" "$broken" --version "$version"
done
# A description that is right by itself and other than that of the other build: as when a public name were in one build only.
framework=net11.0
broken=$(documented 's|(<member name="T:NuxPdf\.PdfPage">\s*<summary>)|$1x|')
refused "another description for one build than for the other" "lib/net11.0/NuxPdf.xml in $core is not the same as for net10.0" "$broken" --version "$version"

# nuget.org goes by the id inside a package, so a file with the right name and another package
# inside would be published as that other package.
for file in "${files[@]}"; do
  id=$(id_of "$file")
  broken=$(copy)
  edit "$broken" "$file" "$id" "s|<id>$id</id>|<id>${id}X</id>|"
  refused "$file with another package inside" "$file holds the package '${id}X', expected '$id'" "$broken" --version "$version"
done

broken=$(copy)
edit "$broken" "$core" NuxPdf 's|<id>NuxPdf</id>|<id>nuxpdf</id>|'
refused "an id that differs in case only" "holds the package 'nuxpdf', expected 'NuxPdf'" "$broken"

broken=$(copy)
edit "$broken" "$core" NuxPdf 's|<id>NuxPdf</id>|<id>NuxPdf</id><id>Other</id>|'
refused "a package that gives two ids" "<metadata> must hold <id> once. It holds 2" "$broken"

broken=$(copy)
unzip -p "$broken/$fonts" NuxPdf.Fonts.nuspec > "$work/fonts.nuspec"
change "$broken/$core" replace NuxPdf.nuspec "$work/fonts.nuspec"
refused "the description of the other package under this package's name" "$core holds the package 'NuxPdf.Fonts', expected 'NuxPdf'" "$broken"

# The description is read as XML, as NuGet reads it, and not by its letters: what is written in a
# way a reader of letters would pass over, or hidden from NuGet in a comment, does not get through.
broken=$(copy)
edit "$broken" "$core" NuxPdf 's|<id>NuxPdf</id>|<id >Evil</id>|'
refused "an id whose element is written with a space" "$core holds the package 'Evil', expected 'NuxPdf'" "$broken"

broken=$(copy)
edit "$broken" "$core" NuxPdf 's|<id>NuxPdf</id>|<!--<id>NuxPdf</id>--><id >Evil</id>|'
refused "the right id in a comment and another one as the id" "NuxPdf.nuspec in $core holds a comment" "$broken"

broken=$(copy)
edit "$broken" "$core" NuxPdf 's|<version>[^<]*</version>|<version >9.9.9</version>|'
refused "a version whose element is written with a space" "the packages have different versions: NuxPdf '9.9.9'" "$broken"

broken=$(copy)
edit "$broken" "$core" NuxPdf 's|<version>[^<]*</version>|<!--&--><version >9.9.9</version>|'
refused "the right version in a comment and another one as the version" "NuxPdf.nuspec in $core holds a comment" "$broken" --version "$version"

broken=$(copy)
edit "$broken" "$core" NuxPdf 's|<id>NuxPdf</id>|<id><![CDATA[NuxPdf]]></id>|'
refused "an id in a CDATA section" "holds a CDATA section" "$broken"

broken=$(copy)
edit "$broken" "$core" NuxPdf 's|<package |<!DOCTYPE package [<!ENTITY fonts "NuxPdf.Fonts">]><package |'
refused "a description with a document type" "is not XML that can be read" "$broken"

broken=$(copy)
edit "$broken" "$core" NuxPdf 's|<metadata>|<metadata><?evil now?>|'
refused "a description with a processing instruction" "holds a processing instruction" "$broken"

broken=$(copy)
edit "$broken" "$core" NuxPdf 's|</metadata>|</metadata|'
refused "a description that is not well-formed" "is not XML that can be read" "$broken"

broken=$(copy)
edit "$broken" "$core" NuxPdf 's|</metadata>|<developmentDependency>true</developmentDependency></metadata>|'
refused "an element dotnet pack does not write for this package" "<metadata> holds <developmentDependency>, which does not belong" "$broken"

broken=$(copy)
edit "$broken" "$core" NuxPdf 's|</metadata>|<x:title xmlns:x="urn:x">NuxPdf</x:title></metadata>|'
refused "an element in another namespace" "holds <title> in another namespace" "$broken"

broken=$(copy)
edit "$broken" "$core" NuxPdf 's|<metadata>|<metadata minClientVersion="99.0">|'
refused "an attribute dotnet pack does not write" "<metadata> has the attribute 'minClientVersion'" "$broken"

# An attribute has a plain name, in no namespace. xml:lang and xml:space need no declaration, so
# they are the attributes in another namespace that can be written without one.
broken=$(copy)
edit "$broken" "$core" NuxPdf 's|<description>|<description xml:lang="en">|'
refused "an attribute in another namespace" "<description> has the attribute 'lang' in the namespace http://www.w3.org/XML/1998/namespace" "$broken"

broken=$(copy)
edit "$broken" "$core" NuxPdf 's|<metadata>|<metadata xml:space="preserve">|'
refused "an attribute that changes how the description is read" "<metadata> has the attribute 'space' in the namespace http://www.w3.org/XML/1998/namespace" "$broken"

# One namespace is declared, the package's own, on <package>: no prefix beside it, and not once
# more further in.
broken=$(copy)
edit "$broken" "$core" NuxPdf 's|<package |<package xmlns:x="urn:x" |'
refused "a second namespace, declared with a prefix" "<package> declares a namespace, x=\"urn:x\"" "$broken"

broken=$(copy)
own=$(unzip -p "$broken/$core" NuxPdf.nuspec | sed -n 's|.*<package xmlns="\([^"]*\)".*|\1|p')
edit "$broken" "$core" NuxPdf "s|<metadata>|<metadata xmlns=\"$own\">|"
refused "the package's namespace declared once more, further in" "<metadata> declares a namespace, xmlns=\"$own\"" "$broken"

broken=$(copy)
edit "$broken" "$core" NuxPdf 's|<metadata>|<metadata>words|'
refused "words between the elements" "<metadata> holds words between its elements" "$broken"

broken=$(copy)
edit "$broken" "$core" NuxPdf 's|</metadata>|</metadata><files><file src="evil.dll" target="lib/net10.0" /></files>|'
refused "a list of files beside the metadata" "<package> holds <files>, which does not belong" "$broken"

# The dependency: exactly one, on exactly the fonts of this version, with nothing held back.
broken=$(copy)
edit "$broken" "$core" NuxPdf 's|<dependency id="NuxPdf.Fonts" version="[^"]*"|<dependency id="NuxPdf.Fonts" version="[9.9.9]"|'
refused "NuxPdf depending on another version of NuxPdf.Fonts" "must depend on exactly NuxPdf.Fonts $version" "$broken" --version "$version"

broken=$(copy)
edit "$broken" "$core" NuxPdf "s|<dependency id=\"NuxPdf.Fonts\" version=\"[^\"]*\"|<dependency id=\"NuxPdf.Fonts\" version=\"$version\"|"
refused "NuxPdf depending on that version of NuxPdf.Fonts or any later one" "must depend on exactly NuxPdf.Fonts $version" "$broken" --version "$version"

broken=$(copy)
edit "$broken" "$core" NuxPdf 's|<dependency id="NuxPdf.Fonts"|<dependency id="Other.Fonts"|'
refused "NuxPdf depending on another package" "must depend on exactly NuxPdf.Fonts $version" "$broken" --version "$version"

broken=$(copy)
edit "$broken" "$core" NuxPdf 's|\(<dependency id="NuxPdf.Fonts"[^>]*>\)|\1<dependency id="Other" version="1.0.0" />|'
refused "two dependencies on one line" "must have exactly one dependency for net10.0, found 2" "$broken" --version "$version"

broken=$(copy)
edit "$broken" "$core" NuxPdf 's|</dependencies>|<group targetFramework="netstandard2.0" /></dependencies>|'
refused "one more group of dependencies, with nothing in it" "the dependencies must be for net10.0 and net11.0, each once, and for nothing else" "$broken" --version "$version"

broken=$(copy)
edit "$broken" "$core" NuxPdf 's|<group targetFramework="net10.0">|<group targetFramework="net9.0">|'
refused "the dependency for another framework" "the dependencies must be for net10.0 and net11.0" "$broken" --version "$version"

# What Visual Studio and nuget.org show as the frameworks of the package: one group for each build.
for framework in "${frameworks[@]}"; do
  broken=$(copy)
  edit "$broken" "$core" NuxPdf "/<group targetFramework=\"$framework\">/,/<\/group>/d"
  refused "a description that does not name $framework" "the dependencies must be for net10.0 and net11.0" "$broken" --version "$version"

  # In the group of one build only, what is refused in all of them further up.
  broken=$(copy)
  edit "$broken" "$core" NuxPdf "/<group targetFramework=\"$framework\">/,/<\/group>/s|<dependency .*/>||"
  refused "a build for $framework that does not ask for the fonts" "must have exactly one dependency for $framework, found 0" "$broken" --version "$version"
  broken=$(copy)
  edit "$broken" "$core" NuxPdf "/<group targetFramework=\"$framework\">/,/<\/group>/s|version=\"[^\"]*\"|version=\"$version\"|"
  refused "a build for $framework that takes later fonts too" "must depend on exactly NuxPdf.Fonts $version" "$broken" --version "$version"
done

broken=$(copy)
edit "$broken" "$core" NuxPdf 's|<group targetFramework="net11.0">|<group targetFramework="net10.0">|'
refused "two groups for one framework" "the dependencies must be for net10.0 and net11.0, each once" "$broken" --version "$version"

broken=$(copy)
edit "$broken" "$core" NuxPdf 's|<dependencies>|<dependencies><dependency id="Other" version="1.0.0" />|'
refused "a dependency beside the groups" "<dependencies> holds something that is not a <group>" "$broken" --version "$version"

broken=$(copy)
edit "$broken" "$core" NuxPdf 's|</metadata>|<dependencies /></metadata>|'
refused "a second list of dependencies" "<metadata> must hold <dependencies> once. It holds 2" "$broken" --version "$version"

# NuGet gives a project of a dependency what include names and exclude does not: with either of
# these, NuxPdf would be installed and NuxPdf.Fonts would not reach the program.
broken=$(copy)
edit "$broken" "$core" NuxPdf 's|exclude="Build,Analyzers"|include="None" exclude="Build,Analyzers"|'
refused "a dependency that includes nothing" "<dependency> has the attribute 'include'" "$broken" --version "$version"

broken=$(copy)
edit "$broken" "$core" NuxPdf 's|exclude="Build,Analyzers"|exclude="Runtime,Compile,Build,Analyzers"|'
refused "a dependency that excludes what runs" "must take everything of NuxPdf.Fonts that a project needs" "$broken" --version "$version"

broken=$(copy)
edit "$broken" "NuxPdf.$version.snupkg" NuxPdf 's|exclude="Build,Analyzers"|include="None" exclude="Build,Analyzers"|'
refused "the same in the symbols package" "<dependency> has the attribute 'include'" "$broken" --version "$version"

broken=$(copy)
edit "$broken" "$fonts" NuxPdf.Fonts 's|<group targetFramework="net10.0" />|<group targetFramework="net10.0"><dependency id="Other" version="1.0.0" /></group>|'
refused "NuxPdf.Fonts with a dependency" "the NuxPdf.Fonts package must have no dependencies" "$broken" --version "$version"

# NuxPdf.Signing asks for exactly its NuxPdf, and for one package of Microsoft's, not in a version with known faults.
cms=System.Security.Cryptography.Pkcs
for given in "$version" "[9.9.9]"; do
  broken=$(copy)
  edit "$broken" "$signing" NuxPdf.Signing "s|<dependency id=\"NuxPdf\" version=\"[^\"]*\"|<dependency id=\"NuxPdf\" version=\"$given\"|"
  refused "NuxPdf.Signing asking for NuxPdf $given" "must depend on exactly NuxPdf $version" "$broken" --version "$version"
done
for given in 10.0.12 9.0.99 10.0.13-preview.1 "[10.0.16]"; do
  broken=$(copy)
  edit "$broken" "$signing" NuxPdf.Signing "s|<dependency id=\"$cms\" version=\"[^\"]*\"|<dependency id=\"$cms\" version=\"$given\"|"
  refused "NuxPdf.Signing asking for $cms $given" "asks for $cms '$given'" "$broken" --version "$version"
done
broken=$(copy)
edit "$broken" "$signing" NuxPdf.Signing "s|<dependency id=\"$cms\"|<dependency id=\"Other\"|"
refused "NuxPdf.Signing depending on another package" "must depend on exactly NuxPdf $version" "$broken" --version "$version"
broken=$(copy)
edit "$broken" "$signing" NuxPdf.Signing "s|<dependency id=\"$cms\"|<dependency id=\"Other\" version=\"1.0.0\" exclude=\"Build,Analyzers\" />&|"
refused "NuxPdf.Signing with a third dependency" "must have exactly two dependencies, NuxPdf and $cms, found 3" "$broken" --version "$version"
broken=$(copy)
edit "$broken" "$signing" NuxPdf.Signing "s|<dependency id=\"$cms\" version=\"[^\"]*\"|<dependency id=\"NuxPdf\" version=\"[$version]\"|"
refused "NuxPdf.Signing asking twice for NuxPdf" "one package is asked for twice" "$broken" --version "$version"
broken=$(copy)
edit "$broken" "$signing" NuxPdf.Signing "s|\(<dependency id=\"$cms\".*\)exclude=\"Build,Analyzers\"|\1exclude=\"Runtime,Build,Analyzers\"|"
refused "NuxPdf.Signing holding back what runs" "must take everything of $cms that a project needs" "$broken" --version "$version"
broken=$(copy)
edit "$broken" "NuxPdf.Signing.$version.snupkg" NuxPdf.Signing "s|<dependency id=\"NuxPdf\" version=\"[^\"]*\"|<dependency id=\"NuxPdf\" version=\"$version\"|"
refused "the same in its symbols package" "must depend on exactly NuxPdf $version" "$broken" --version "$version"
broken=$(copy)
edit "$broken" "$core" NuxPdf "s|<dependency id=\"NuxPdf.Fonts\" version=\"[^\"]*\"|<dependency id=\"$cms\" version=\"10.0.16\"|"
refused "NuxPdf itself depending on Microsoft's package" "must depend on exactly NuxPdf.Fonts $version" "$broken" --version "$version"
broken=$(copy)
edit "$broken" "$signing" NuxPdf.Signing 's|<license type="expression">[^<]*</license>|<license type="expression">GPL-3.0-only</license>|'
refused "NuxPdf.Signing under another licence" "the NuxPdf.Signing package must be licensed MIT and nothing else" "$broken"
broken=$(copy)
edit "$broken" "$signing" NuxPdf.Signing 's|<version>[^<]*</version>|<version>9.9.9</version>|'
refused "NuxPdf.Signing in another version" "the packages have different versions" "$broken"
broken=$(copy)
unzip -p "$broken/$signing" lib/net10.0/NuxPdf.Signing.xml | sed 's|<member name="T:NuxPdf.Signing.PdfSigner">|<member name="T:NuxPdf.Signing.Hidden">|' > "$work/changed"
change "$broken/$signing" replace lib/net10.0/NuxPdf.Signing.xml "$work/changed"
refused "NuxPdf.Signing with descriptions of something else" "lib/net10.0/NuxPdf.Signing.xml in $signing" "$broken" --version "$version"

# NuxPdf.Hyphenation asks for exactly its NuxPdf and for nothing else.
for given in "$version" "[9.9.9]"; do
  broken=$(copy)
  edit "$broken" "$hyphenation" NuxPdf.Hyphenation "s|<dependency id=\"NuxPdf\" version=\"[^\"]*\"|<dependency id=\"NuxPdf\" version=\"$given\"|"
  refused "NuxPdf.Hyphenation asking for NuxPdf $given" "must depend on exactly NuxPdf $version" "$broken" --version "$version"
done
broken=$(copy)
edit "$broken" "$hyphenation" NuxPdf.Hyphenation 's|<dependency id="NuxPdf"|<dependency id="Other" version="1.0.0" exclude="Build,Analyzers" />&|'
refused "NuxPdf.Hyphenation with a second dependency" "must have exactly one dependency, NuxPdf, found 2" "$broken" --version "$version"
broken=$(copy)
edit "$broken" "$core" NuxPdf "s|<dependency id=\"NuxPdf.Fonts\" version=\"[^\"]*\"|<dependency id=\"NuxPdf.Hyphenation\" version=\"[$version]\"|"
refused "NuxPdf itself depending on the package of patterns" "must depend on exactly NuxPdf.Fonts $version" "$broken" --version "$version"
broken=$(copy)
edit "$broken" "$hyphenation" NuxPdf.Hyphenation 's|<version>[^<]*</version>|<version>9.9.9</version>|'
refused "NuxPdf.Hyphenation in another version" "the packages have different versions" "$broken"

# The packages with the fonts of one language too, and NuxPdf does not ask for them.
for language in "${languages[@]}"; do
  file="NuxPdf.Fonts.$language.$version.nupkg"
  for given in "$version" "[9.9.9]"; do
    broken=$(copy)
    edit "$broken" "$file" "NuxPdf.Fonts.$language" "s|<dependency id=\"NuxPdf\" version=\"[^\"]*\"|<dependency id=\"NuxPdf\" version=\"$given\"|"
    refused "NuxPdf.Fonts.$language asking for NuxPdf $given" "must depend on exactly NuxPdf $version" "$broken" --version "$version"
  done
  broken=$(copy)
  edit "$broken" "$file" "NuxPdf.Fonts.$language" 's|<dependency id="NuxPdf"|<dependency id="Other" version="1.0.0" exclude="Build,Analyzers" />&|'
  refused "NuxPdf.Fonts.$language with a second dependency" "must have exactly one dependency, NuxPdf, found 2" "$broken" --version "$version"
  broken=$(copy)
  edit "$broken" "$core" NuxPdf "s|<dependency id=\"NuxPdf.Fonts\" version=\"[^\"]*\"|<dependency id=\"NuxPdf.Fonts.$language\" version=\"[$version]\"|"
  refused "NuxPdf itself depending on NuxPdf.Fonts.$language" "must depend on exactly NuxPdf.Fonts $version" "$broken" --version "$version"
  broken=$(copy)
  edit "$broken" "$file" "NuxPdf.Fonts.$language" 's|<version>[^<]*</version>|<version>9.9.9</version>|'
  refused "NuxPdf.Fonts.$language in another version" "the packages have different versions" "$broken"
done

# The property that such a package adds has its description under a name of the compiler's.
broken=$(copy)
unzip -p "$broken/$georgian" lib/net10.0/NuxPdf.Fonts.Georgian.xml | perl -0pe 's|<member name="P:.*?</member>||s' > "$work/changed"
change "$broken/$georgian" replace lib/net10.0/NuxPdf.Fonts.Georgian.xml "$work/changed"
refused "a font package without the description of its property" "lib/net10.0/NuxPdf.Fonts.Georgian.xml in $georgian has no description of what a program can use: P:" "$broken" --version "$version"

# What else the description says that a project or a person goes by.
broken=$(copy)
edit "$broken" "$core" NuxPdf 's|<license type="expression">MIT</license>|<license type="expression">GPL-3.0-only</license>|'
refused "NuxPdf under another licence" "the NuxPdf package must be licensed MIT and nothing else" "$broken"

broken=$(copy)
edit "$broken" "$fonts" NuxPdf.Fonts 's|<license type="expression">[^<]*</license>|<license type="expression">MIT</license>|'
refused "NuxPdf.Fonts without the licence of the fonts" "the NuxPdf.Fonts package must be licensed 'OFL-1.1 AND MIT'" "$broken"

broken=$(copy)
edit "$broken" "$core" NuxPdf 's|<licenseUrl>[^<]*</licenseUrl>|<licenseUrl>https://example.invalid/licence</licenseUrl>|'
refused "a licence address that is not the licence's" "the licence is at 'https://example.invalid/licence'" "$broken"

broken=$(copy)
edit "$broken" "$core" NuxPdf 's|<projectUrl>[^<]*</projectUrl>|<projectUrl>https://example.invalid/</projectUrl>|'
refused "a project address that is not the project's" "the project is at 'https://example.invalid/'" "$broken"

broken=$(copy)
edit "$broken" "$core" NuxPdf 's|<repository type="git" url="[^"]*"|<repository type="git" url="https://example.invalid/NuxPdf"|'
refused "a repository that is not the project's" "the repository must be the git repository at" "$broken"

broken=$(copy)
edit "$broken" "NuxPdf.$version.snupkg" NuxPdf 's|<packageType name="SymbolsPackage"|<packageType name="Dependency"|'
refused "a symbols package that says it is a package" "NuxPdf.$version.snupkg is not a symbols package" "$broken"

# The versions inside the files.
broken=$(copy)
edit "$broken" "$fonts" NuxPdf.Fonts 's|<version>[^<]*</version>|<version>9.9.9</version>|'
refused "the two packages with different versions" "the packages have different versions" "$broken"

broken=$(copy)
edit "$broken" "NuxPdf.$version.snupkg" NuxPdf 's|<version>[^<]*</version>|<version>9.9.9</version>|'
refused "a symbols package of another version under the right name" "NuxPdf.$version.snupkg holds version '9.9.9'" "$broken"

# The commit the files record, and where the source links lead.
for file in "${files[@]}"; do
  broken=$(copy)
  edit "$broken" "$file" "$(id_of "$file")" "s|commit=\"[^\"]*\"|commit=\"$other_commit\"|"
  refused "$file built from another commit" "$file records the commit '$other_commit', expected '$commit'" "$broken" --commit "$commit"
done

broken=$(copy)
edit "$broken" "$core" NuxPdf 's| commit="[^"]*"||'
refused "a package that records no commit" "$core records the commit ''" "$broken" --commit "$commit"
accepted "a package that records no commit, when no commit is expected" "$broken" --version "$version"

broken=$(copy)
edit "$broken" "$core" NuxPdf 's|<repository [^>]*>||'
refused "a package that does not say where it comes from" "<metadata> has no <repository>" "$broken" --version "$version"

# Every package says it comes from another commit, and the source links in the symbols still
# lead to the one they were built from.
broken=$(copy)
for file in "${files[@]}"; do
  edit "$broken" "$file" "$(id_of "$file")" "s|commit=\"[^\"]*\"|commit=\"$other_commit\"|"
done
refused "source links that lead to another commit than the package records" "have no source link" "$broken" --commit "$other_commit"

# The check itself is built from everything in tools/PackageCheck, and a check that cannot be
# built checks nothing. In a copy of it: it is built and accepts the packages; then a new file
# that is not C# lies beside the others, and the next run notices it, builds again, fails, and
# says that no package was checked.
mkdir -p "$work/tools/PackageCheck"
cp "$here/check-packages.sh" "$work/tools/"
cp "$here/PackageCheck/"*.cs "$here/PackageCheck/"*.csproj "$work/tools/PackageCheck/"
cases=$((cases + 1))
bash "$work/tools/check-packages.sh" "$good" > /dev/null 2> "$work/errors" \
  || problem "a copy of the check, built anew: refused the packages as packed. It said: $(cat "$work/errors")"
echo "this is not C#" > "$work/tools/PackageCheck/More.cs"
touch -d "now + 5 seconds" "$work/tools/PackageCheck/More.cs"
cases=$((cases + 1))
status=0
bash "$work/tools/check-packages.sh" "$good" > /dev/null 2> "$work/errors" || status=$?
if [ "$status" -ne 2 ] || ! grep -q -F "could not be built. No package was checked." "$work/errors"; then
  problem "a new source file that cannot be compiled: exit code $status, expected 2 and 'could not be built. No package was checked.' It said: $(tail -n 3 "$work/errors")"
fi

if [ "$failed" -ne 0 ]; then exit 1; fi
echo "check-packages.sh OK: $cases cases."
