#!/usr/bin/env bash
# Attaches the tag's packages, which the release workflow's Windows job left
# in build/{xbox,desktop}-sideload/ and build/store/, to the tag's GitHub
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

assets=()
stores=0
unidentified=""
for app in xbox desktop; do
    [ -d "build/$app-sideload" ] || die "no sideload package in build/$app-sideload"
    [ -n "$(find "build/$app-sideload" -name '*.cer' -print -quit)" ] ||
        die "no certificate in build/$app-sideload"
    zip="build/rabbit-ears-$app-$tag-sideload.zip"
    (cd "build/$app-sideload" && zip -qr "../${zip#build/}" .)
    assets+=("$zip")
    # Partner Center takes only a package with its product identity.
    manifest="shells/$app/Package.appxmanifest"
    if grep -q 'Publisher="CN=replace-me"' "$manifest"; then
        unidentified+=" The $app Store package is left out until $manifest has the Partner Center product identity."
        continue
    fi
    upload="$(find "build/store/$app" -name '*.msixupload' | head -1)"
    [ -n "$upload" ] || die "no Store upload package in build/store/$app"
    store="build/rabbit-ears-$app-$tag.msixupload"
    cp "$upload" "$store"
    assets+=("$store")
    stores=$((stores + 1))
done

notes="$(scripts/release-notes.sh "$tag")

Xbox: install rabbit-ears-xbox-$tag-sideload.zip on an Xbox in Developer Mode through its Device Portal: the package, its certificate and the dependency packages. Windows: trust RabbitEars.cer from rabbit-ears-desktop-$tag-sideload.zip, then install its bundle with the runtime in Dependencies."
[ "${WINDOWS_SIGNING_PFX_SET:-}" = true ] ||
    notes+=" The sideload packages are signed with a throwaway certificate, not the publisher's."
[ "$stores" -eq 0 ] || notes+=" Submit each .msixupload in Partner Center."
notes+="$unidentified"
# A re-run finds the release its first attempt made.
gh release create "$tag" "${assets[@]}" --verify-tag --title "Rabbit Ears for Windows $version" --notes "$notes" ||
    gh release upload "$tag" "${assets[@]}" --clobber
