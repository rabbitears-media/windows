#!/usr/bin/env bash
# Writes openapi.yaml, the watch step, possessive and subtitle pick cases every client's tests
# check, and the server's recorded answers (current and future), replica
# snapshots among them, from the server release VERSION names.
#
#   spec.sh <server version>
set -euo pipefail
cd "$(dirname "$0")/.."
version="${1:?usage: spec.sh <server version>}"
raw="https://raw.githubusercontent.com/rabbitears-media/server/v$version"
tests=shared/RabbitEars.Core.Tests
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
curl --fail --silent --show-error --max-time 60 "$raw/server/api/openapi.yaml" -o "$work/openapi.yaml"
curl --fail --silent --show-error --max-time 60 "$raw/fixtures/watch-step.json" -o "$work/watch-step.json"
curl --fail --silent --show-error --max-time 60 "$raw/fixtures/possessive.json" -o "$work/possessive.json"
curl --fail --silent --show-error --max-time 60 "$raw/fixtures/subtitle-pick.json" -o "$work/subtitle-pick.json"
curl --fail --silent --show-error --location --max-time 120 \
    "https://github.com/rabbitears-media/server/releases/download/v$version/rabbit-ears-contract-fixtures-v$version.tar.gz" \
    -o "$work/fixtures.tar.gz"
mkdir "$work/contract"
tar xzf "$work/fixtures.tar.gz" -C "$work/contract"
mv "$work/openapi.yaml" openapi.yaml
mv "$work/watch-step.json" "$work/possessive.json" "$work/subtitle-pick.json" "$tests/Resources/"
rm -rf "$tests/Contract/current" "$tests/Contract/future"
mv "$work/contract/current" "$work/contract/future" "$tests/Contract/"
echo "openapi.yaml, $tests/Resources/ and $tests/Contract/{current,future} are the server's v$version"
