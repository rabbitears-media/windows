#!/usr/bin/env bash
# Writes shared/RabbitEars.Api/Generated/ from openapi.yaml with Kiota. Kiota's
# YAML reader rejects some plain scalars the spec uses (a ':' inside a flow
# mapping's value), so the spec goes through Ruby's YAML reader to JSON first.
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p build
ruby -rdate -ryaml -rjson -e 'puts JSON.pretty_generate(YAML.load_file(ARGV[0], permitted_classes: [Date, Time]))' \
    openapi.yaml > build/openapi.json
dotnet tool restore > /dev/null
DOTNET_ROLL_FORWARD=Major dotnet kiota generate --language CSharp \
    --openapi build/openapi.json \
    --output shared/RabbitEars.Api/Generated \
    --namespace-name RabbitEars.Api \
    --class-name RabbitEarsApiClient \
    --exclude-backward-compatible \
    --clean-output \
    --log-level Error
