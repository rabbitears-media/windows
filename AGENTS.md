@./README.md
@../server/AGENTS.md

- Red-green: write the failing test first, then the minimum code. Judge
  coverage by the defects caught at seams: the API boundary, the shell
  bridge, playback.
- Comments explain intent, invariants and side effects of non-obvious code.
  Never what the code does, never history or rationale.
- No Markdown beyond `README.md` and `AGENTS.md`. No ADRs, no decision logs.
- Never edit `openapi.yaml`, `test/resources/watch-step.json` or
  `test/resources/possessive.json`; `make core` and `make spec` replace them
  whole from a server release.
- The apps may assume the API of the core package's version and nothing
  newer.
- The page and the shell speak only the messages `src/shared/platform/host.ts`
  defines; a change to one side changes the other in the same commit.
- Only the owner raises `M.m`, in `package.json`'s `version`; the build
  number is stamped by the build and never committed.
- Store temporal values as UTC instants.
