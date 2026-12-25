SHELL        := /bin/bash
# The real binary, which `timeout` can run; a shell builtin named `command` is no program on Linux.
NPM          := $(shell command -v npm || echo npm)
NPX          := $(shell command -v npx || echo npx)
CORE_URL      = https://github.com/rabbitears-media/server/releases/download/v$(VERSION)/rabbit-ears-core-$(VERSION).tgz

.DEFAULT_GOAL := help
.PHONY: help deps core spec build package-xbox package-desktop test test-unit style format lint screenshots deploy release clean

help: ## Print this target list
	@grep -hE '^[a-z0-9-]+:.*##' $(MAKEFILE_LIST) | awk 'BEGIN {FS = ":.*## "}; {printf "  %-16s %s\n", $$1, $$2}'

deps: ## Install npm packages from the lockfile, the core package among them
	$(NPM) ci --no-audit --no-fund

core: ## Build against server release VERSION: its core package, spec and watch step cases (make core VERSION=0.59.1)
	@[ -n "$(VERSION)" ] || { echo "usage: make core VERSION=<server version>" >&2; exit 64; }
	$(NPM) install --no-audit --no-fund --save-exact "@rabbit-ears/core@$(CORE_URL)"
	$(MAKE) --no-print-directory spec VERSION=$(VERSION)

spec: ## Replace openapi.yaml and test/resources/watch-step.json with server release VERSION's
	@[ -n "$(VERSION)" ] || { echo "usage: make spec VERSION=<server version>" >&2; exit 64; }
	scripts/spec.sh $(VERSION)

build: ## The web app every shell bundles, in dist/
	timeout 300 $(NPM) run -s build

package-xbox: build ## Windows only: the Xbox package in build/xbox/ (MODE=SideloadOnly or StoreUpload)
	pwsh -NoProfile -File shells/xbox/package.ps1 -Mode $(or $(MODE),SideloadOnly)

package-desktop: build ## Windows only: the desktop package in build/desktop/ (MODE=SideloadOnly or StoreUpload)
	pwsh -NoProfile -File shells/desktop/package.ps1 -Mode $(or $(MODE),SideloadOnly)

test: style lint test-unit build ## Every gate CI enforces on Linux

test-unit: ## Vitest in jsdom: models, the bridge, screens and the player against fake servers
	timeout 600 $(NPM) run -s unit

style: ## Prettier in checking mode
	$(NPM) run -s style

format: ## Prettier in place
	$(NPM) run -s format

lint: ## Type checking, then ESLint
	timeout 300 $(NPM) run -s typecheck
	timeout 300 $(NPM) run -s lint

screenshots: build ## Store screenshots in screenshots/xbox/ and screenshots/windows/ from the demo server, in headless Chromium (ONLY=01,05 for some)
	timeout 600 $(NPX) playwright install chromium
	timeout 900 node scripts/screenshots.mjs $(ONLY)

deploy: ## Tag origin/main v<version> once CI is green there, and push the tag
	scripts/cut-release.sh --yes

release: ## CI only, on a v* tag: attach the packages and notes to TAG's GitHub release
	scripts/release.sh $(TAG)

clean: ## Remove build products and node_modules
	rm -rf build dist node_modules test-results
