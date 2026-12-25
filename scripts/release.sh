#!/usr/bin/env bash
# Attaches the tag's Xbox packages, which the release workflow's Windows job
# left in build/xbox-sideload/ and build/xbox-store/, to the tag's GitHub
# release for the owner to install or submit.
#
#   release.sh v<version>
set -euo pipefail
cd "$(dirname "$0")/.."

die() { echo "error: $*" >&2; exit 1; }

tag="${1:?usage: release.sh v<version>}"
[ -n "${CI:-}" ] || die "releases are produced by CI only; cut one with: make deploy"
[ -n "${GH_TOKEN:-}" ] || die "GH_TOKEN is not set"
scripts/cut-release.sh --check "$tag"
version="${tag#v}"

sideload="build/rabbit-ears-xbox-$tag-sideload.zip"
[ -d build/xbox-sideload ] || die "no sideload package in build/xbox-sideload"
(cd build/xbox-sideload && zip -qr "../${sideload#build/}" .)
upload="$(find build/xbox-store -name '*.msixupload' -o -name '*.appxupload' | head -1)"
[ -n "$upload" ] || die "no Store upload package in build/xbox-store"
store="build/rabbit-ears-xbox-$tag.${upload##*.}"
cp "$upload" "$store"

notes="$(scripts/release-notes.sh "$tag")

Install ${sideload##*/} on an Xbox in Developer Mode through its Device Portal: the package, its certificate and the dependency packages. Submit ${store##*/} in Partner Center."
# A re-run finds the release its first attempt made.
gh release create "$tag" "$sideload" "$store" --verify-tag --title "Xbox $version" --notes "$notes" ||
    gh release upload "$tag" "$sideload" "$store" --clobber
