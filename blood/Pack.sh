#!/bin/sh
# Builds the app and packs what it needs into EndlessWrite-<version>.zip next to this file. Run it in Git Bash.
cd "$(dirname "$0")" || exit 1
version=$(sed -n 's/^pub const VERSION: str = "\(.*\)"$/\1/p' app/window.blood)
temp=$(mktemp -d); to="$temp/EndlessWrite-Blood"; mkdir -p "$to/data"
sh ./Build.sh "$(cygpath -m "$to/EndlessWriteBlood.exe")" || exit 1
[ -s "$to/EndlessWriteBlood.exe" ] || exit 1
cp README.md ../LICENSE "$to/"; cp vendor/ui/LICENSE "$to/LICENSE-Blood.txt"
{ printf '# What changed\n\n'; cat CHANGELOG.md; printf '\n'; tail -n +5 ../CHANGELOG.md; } > "$to/CHANGELOG.md"
cp ../data/ATTRIBUTION.md "$to/data/"
for l in en ru uk; do cp "../data/$l.txt" "../data/$l.fix.txt" "$to/data/"; done
zip="$(pwd -W)/EndlessWrite-$version.zip"; rm -f "$zip"
powershell -NoProfile -Command "Compress-Archive -LiteralPath '$(cygpath -w "$to")' -DestinationPath '$zip'" || exit 1
sha256sum "$to/EndlessWriteBlood.exe" "$zip"
rm -rf "$temp"
