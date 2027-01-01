#!/usr/bin/env bash
# Writes shared/RabbitEars.Api/Generated/ from openapi.yaml with Kiota. Kiota's
# YAML reader rejects some plain scalars the spec uses (a ':' inside a flow
# mapping's value), so the spec goes through Ruby's YAML reader to JSON first.
# A description beside a $ref to an enum or object schema is dropped there:
# Kiota gives it to the generated type or not depending on its walk order.
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p build
ruby -rdate -ryaml -rjson -e '
    spec = YAML.load_file(ARGV[0], permitted_classes: [Date, Time])
    schemas = spec.dig("components", "schemas")
    typed = ->(ref) do
        target = ref.start_with?("#/components/schemas/") && schemas[ref.split("/").last]
        target && (target.key?("enum") || target["type"] == "object" || target.key?("properties"))
    end
    strip = ->(node) do
        case node
        when Hash
            node.delete("description") if node.key?("$ref") && typed.(node["$ref"])
            node.each_value { |value| strip.(value) }
        when Array
            node.each { |value| strip.(value) }
        end
    end
    strip.(spec)
    puts JSON.pretty_generate(spec)' \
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
