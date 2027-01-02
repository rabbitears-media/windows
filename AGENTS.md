@./README.md
@../server/AGENTS.md

- Red-green: write the failing test first, then the minimum code. Judge
  coverage by the defects caught at seams: the API boundary, the view
  models, playback.
- Comments explain intent, invariants and side effects of non-obvious code.
  Never what the code does, never history or rationale.
- No Markdown beyond `README.md` and `AGENTS.md`. No ADRs, no decision logs.
- Never edit `openapi.yaml`, `shared/RabbitEars.Api/Generated/` or
  `shared/RabbitEars.Core.Tests/Resources/`; `make spec` and `make generate`
  replace them whole from a server release.
- The apps may assume the API of `openapi.yaml`'s version and nothing newer.
- Logic belongs in `shared/RabbitEars.Core`, where it is tested off Windows:
  no Windows or UI framework types there, and nothing that defeats Native AOT
  or trimming (no reflection-based serialization). Pages bind view models with
  `x:Bind` and show display-ready strings the view model formats. No WebView,
  HTML or script UI.
- XAML compiles only on Windows: `make check` covers `shared/`, and CI's
  Windows jobs build both apps. The Xbox project builds with Visual Studio's
  MSBuild, not `dotnet build`.
- Screens read the replica (`shared/RabbitEars.Core/Sync/`, the `*Rows`
  readers), never the API for what it holds. Each follows only the replica
  changes it shows, holds the echoes of its own writes, re-reads only what
  changed, and does nothing while hidden or under the player. A lookup of one
  item uses a correlated `EXISTS`, never a scan of the library. Polls and
  retries are bounded with growing delays and stop in the background. The
  player's own position events drive the player clock.
- A write the server can replay goes through `ActionQueue`: applied to the
  replica at once, with the rows it touches, and queued. What only the server
  can do stays a request and turns off while `SignedIn.Offline`; Play asks
  `SignedIn.Plays`, which a downloaded title passes offline.
- Replica and queue behavior matches the apple, android and vega clients.
  Where they differ, follow the majority (apple when there is none) and file
  the difference for the owner.
- `ActionQueue.ReplayVersion` is the `apiVersion` every queued batch carries:
  the oldest server release that replays each request the app queues.
  `ReplayVersionTests` hashes those requests from `openapi.yaml` and compares
  `ActionQueue.ReplayFingerprint`. When a queued operation changes, it prints
  the new fingerprint; keep `ReplayVersion` when the oldest recorded
  release's spec (`v0.60.0`'s `server/api/openapi.yaml`, copied over the
  test build's `Repository/openapi.yaml`) gives the same fingerprint, and
  raise it otherwise. `make spec` leaves both alone.
- An optional part that `Health.features` names never raises
  `ReplayVersion`: record it only when the server's last known features list
  it, and add it to `ActionQueue.GatedParts`.
- Only the owner raises `M.m`, in `version.json`'s `version`; the build
  number is stamped by the build and never committed.
- Store temporal values as UTC instants.
- Client/server compatibility, as `../server/AGENTS.md` defines it:
  - Every request names the client, `xbox` or `windows` by the app that
    runs, and `ClientInfo.ApiVersion`, the server release it is built for.
  - Tolerate what a newer server adds: unknown fields are ignored, and an
    unknown enum value, which the generated client reads as null, leaves its
    element out. An absent optional field means its documented default.
  - Send something new only to a server whose `Health.features` lists it:
    `ServerFeatures` in `shared/RabbitEars.Core/Server/`. Gate by a field's
    presence or by `features`, never by version; `ClientInfo.FloorVersion`
    is the only comparison.
  - A field that can't be read turns off only what needs it. Launch and
    sign-in need only a `Me` with a usable profile; they never fail, sign out
    or show a global error for more.
  - `shared/RabbitEars.Core.Tests/Contract/` holds the server's recorded
    answers, never edited by hand: `0.60.0`, the oldest server with a
    recording, and `current` and `future` from the
    `rabbit-ears-contract-fixtures-v<version>.tar.gz` a server release
    attaches, replica snapshots among them. The contract tests read each set
    through the real client, and adopt its snapshot and recorded diff through
    the sync engine; `make spec` pins the replica shape a launch requires,
    `ReplicaShipped.cs`, to `current`'s snapshot. When
    `ClientInfo.FloorVersion` rises to a release with a recording, that
    recording replaces `0.60.0`.
- Never send the device's token over plain http to a server the person did
  not knowingly choose as plain http.
