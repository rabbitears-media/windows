#!/usr/bin/env bash
# Writes openapi.yaml and test/resources/watch-step.json from the server
# release VERSION names: its spec, and the watch step cases every client's
# tests check.
#
#   spec.sh <server version>
set -euo pipefail
cd "$(dirname "$0")/.."
version="${1:?usage: spec.sh <server version>}"
raw="https://raw.githubusercontent.com/rabbitears-media/server/v$version"
curl --fail --silent --show-error --max-time 60 "$raw/server/api/openapi.yaml" -o openapi.yaml.new
curl --fail --silent --show-error --max-time 60 "$raw/fixtures/watch-step.json" -o test/resources/watch-step.json.new
mv openapi.yaml.new openapi.yaml
mv test/resources/watch-step.json.new test/resources/watch-step.json
echo "openapi.yaml and test/resources/watch-step.json are the server's v$version"
