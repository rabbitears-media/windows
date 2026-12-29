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
- Client/server compatibility, as `../server/AGENTS.md` defines it:
  - Every request names the client, `xbox` or `windows` by the app that
    runs, and `API_VERSION`, the server release it is built for.
  - Tolerate what a newer server adds: unknown fields are ignored, and an
    unknown enum value reads as unknown or leaves its element out. An
    absent optional field means its documented default.
  - Send something new only to a server whose `Health.features` lists it:
    `hasFeature` in `src/shared/app/features.ts`, which declares each feature
    with the server release that introduced it. Gate by a field's presence
    or by `features`, never by version; `FLOOR_VERSION` is the only
    comparison.
  - A field that can't be read turns off only what needs it and is reported
    through the model's `Reporter`. Launch and sign-in need only a `Me` with
    a usable profile; they never fail, sign out or show a global error for
    more.
  - `test/contract/` holds the server's recorded answers, never edited by
    hand: `0.60.0`, the oldest server with a recording, and `current` and
    `future` from the `rabbit-ears-contract-fixtures-v<version>.tar.gz` a
    server release attaches (`make -C server fixtures` in a server checkout
    records the same), without the replica snapshot this client does not
    read. `test/contract.test.tsx` reads each set through the app. When
    `FLOOR_VERSION` rises to a release with a recording, that recording
    replaces `0.60.0`.
