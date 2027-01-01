SHELL        := /bin/bash
SHARED_TESTS  = shared/RabbitEars.Core.Tests
FORMATTED     = shared/RabbitEars.Core/RabbitEars.Core.csproj shared/RabbitEars.Core.Tests/RabbitEars.Core.Tests.csproj shared/RabbitEars.Windows/RabbitEars.Windows.csproj

.DEFAULT_GOAL := help
.PHONY: help deps spec generate licenses build test check format package-xbox package-desktop deploy release clean

help: ## Print this target list
	@grep -hE '^[a-z0-9-]+:.*##' $(MAKEFILE_LIST) | awk 'BEGIN {FS = ":.*## "}; {printf "  %-16s %s\n", $$1, $$2}'

deps: ## Restore the shared projects' packages and the Kiota tool
	timeout 300 dotnet tool restore
	timeout 600 dotnet restore $(SHARED_TESTS)
	timeout 600 dotnet restore shared/RabbitEars.Windows

spec: ## Build against server release VERSION: its spec, shared test cases and recorded answers, and the API client (make spec VERSION=0.63.0)
	@[ -n "$(VERSION)" ] || { echo "usage: make spec VERSION=<server version>" >&2; exit 64; }
	scripts/spec.sh $(VERSION)
	python3 -I scripts/replica-schema.py shared/RabbitEars.Core.Tests/Contract/current/snapshot.sqlite
	$(MAKE) --no-print-directory generate

generate: ## Rewrite shared/RabbitEars.Api/Generated/ from openapi.yaml with Kiota
	timeout 600 scripts/generate-api.sh

licenses: ## Rewrite the open-source package list Credits shows from the packages the apps restore
	python3 -I scripts/open-source.py

build: ## Build the shared projects: everything below the views, Windows' media and storage included
	timeout 600 dotnet build $(SHARED_TESTS)
	timeout 600 dotnet build shared/RabbitEars.Windows

test: ## Unit and contract tests of shared/, against servers in memory
	timeout 900 dotnet test --project $(SHARED_TESTS)

check: ## Every gate CI enforces on Linux: the API client and the open-source list match their sources, formatting, build, tests
	timeout 600 scripts/generate-api.sh
	@git diff --quiet --exit-code -- shared/RabbitEars.Api/Generated && [ -z "$$(git status --porcelain -- shared/RabbitEars.Api/Generated)" ] || \
		{ echo "shared/RabbitEars.Api/Generated/ differs from openapi.yaml: run make generate" >&2; exit 1; }
	python3 -I scripts/open-source.py
	@git diff --quiet --exit-code -- shared/RabbitEars.Core/Settings/open-source.json && [ -z "$$(git status --porcelain -- shared/RabbitEars.Core/Settings/open-source.json)" ] || \
		{ echo "shared/RabbitEars.Core/Settings/open-source.json differs from the restored packages: run make licenses" >&2; exit 1; }
	$(foreach p,$(FORMATTED),timeout 600 dotnet format $(p) --verify-no-changes &&) true
	$(MAKE) --no-print-directory build test

format: ## Format the shared projects in place
	$(foreach p,$(FORMATTED),timeout 600 dotnet format $(p) &&) true

package-xbox: ## Windows only: the Xbox package in build/xbox/ (MODE=SideloadOnly or StoreUpload)
	pwsh -NoProfile -File xbox/package.ps1 -Mode $(or $(MODE),SideloadOnly)

package-desktop: ## Windows only: the desktop package in build/desktop/ (MODE=SideloadOnly or StoreUpload)
	pwsh -NoProfile -File desktop/package.ps1 -Mode $(or $(MODE),SideloadOnly)

deploy: ## Tag origin/main v<version> once CI is green there, and push the tag
	scripts/cut-release.sh --yes

release: ## CI only, on a v* tag: attach the packages and notes to TAG's GitHub release
	scripts/release.sh $(TAG)

clean: ## Remove build products
	rm -rf build
	find shared desktop xbox -type d \( -name bin -o -name obj \) -prune -exec rm -rf {} +
