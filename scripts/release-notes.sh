#!/usr/bin/env bash
# release-notes.sh <tag>: prints Markdown release notes for <tag>, every
# change in its changelog-xbox.json that the previous v* tag's lacks.
set -euo pipefail
tag="${1:?usage: release-notes.sh <tag>}"
prev="$(git describe --tags --abbrev=0 --match 'v[0-9]*' "$tag^" 2>/dev/null || true)"
f=changelog-xbox.json
git cat-file -e "$tag:$f" 2>/dev/null || { echo "$tag has no $f" >&2; exit 1; }

old='[]'
if [ -n "$prev" ]; then old="$(git show "$prev:$f" 2>/dev/null || echo '[]')"; fi
lines="$(git show "$tag:$f" | jq -r --argjson old "$old" \
    '[.[].changes[]] - [$old[].changes[]] | .[] | "- " + .')"
printf '%s\n' "${lines:-No user-facing changes.}"
if [ -n "$prev" ]; then printf '\nSince %s.\n' "$prev"; fi
