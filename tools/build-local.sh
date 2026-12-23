#!/usr/bin/env bash
# Builds the Windows exe without GitHub Actions (cross-build on Linux or macOS with the .NET 10 SDK)
# and, with --upload, puts it on the "beta-build" prerelease on GitHub, where get-beta.ps1 finds it.
#   tools/build-local.sh [--upload]
# Version: on beta, X.Y.Z-beta.N with N counted like CI (commits since the last <VersionPrefix> change, +1).
set -euo pipefail
cd "$(dirname "$0")/.."
repo=jwong-git/MaiFigure
branch=$(git rev-parse --abbrev-ref HEAD)
args=()
if [ "$branch" = "beta" ]; then
  base=$(git log -1 --format=%H -G'<VersionPrefix>' -- src/MaiFigure/MaiFigure.csproj)
  n=$(( $(git rev-list --count "$base"..HEAD) + 1 ))
  args+=("-p:VersionSuffix=beta.$n")
fi
prefix=$(sed -n 's:.*<VersionPrefix>\(.*\)</VersionPrefix>.*:\1:p' src/MaiFigure/MaiFigure.csproj)
version="$prefix${n:+-beta.$n}"
sha=$(git rev-parse --short HEAD)
out=$(mktemp -d)
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
dotnet publish src/MaiFigure -c Release -r win-x64 -p:SelfContained=true -p:PublishSingleFile=true -o "$out/standalone" "${args[@]}" >/dev/null
dotnet publish src/MaiFigure -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -o "$out/small" "${args[@]}" >/dev/null
for f in standalone small; do (cd "$out/$f" && zip -q -9 "$out/MaiFigure-$f.zip" MaiFigure.exe); done
ls -la "$out"/*.zip
echo "Built v$version ($sha) in $out"
[ "${1:-}" = "--upload" ] || exit 0

# GitHub Releases can't be written from the cloud workspace, so the build goes on its own branch
# "beta-build": one commit, replaced (force-pushed) every time, holding the zips and VERSION.txt.
# get-beta.ps1 downloads from there.
pub=$(mktemp -d)
cp "$out"/MaiFigure-standalone.zip "$out"/MaiFigure-small.zip "$pub"/
printf 'v%s\ncommit %s\nbuilt %s by tools/build-local.sh (no GitHub Actions)\n' "$version" "$sha" "$(date -u +%FT%TZ)" > "$pub/VERSION.txt"
url=$(git remote get-url origin)
git -C "$pub" init -q -b beta-build
git -C "$pub" add -A
git -C "$pub" -c user.name="MaiFigure build" -c user.email="build@localhost" commit -q -m "Beta build v$version ($sha)"
git -C "$pub" push -q -f "$url" beta-build
rm -rf "$pub"
echo "Uploaded v$version to branch beta-build"
