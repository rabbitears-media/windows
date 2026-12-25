# Rabbit Ears for Windows
The Xbox app for [Rabbit Ears](https://github.com/rabbitears-media/server), a
self-hosted open-source media server, and the home of its Windows desktop app.
It is for anyone who runs a Rabbit Ears server or is invited to one.

------------------------------------------------------------------------
## How It Works
- Each app is a TypeScript and React web app in a thin native shell that
  shows it in a full-screen WebView2: `src/xbox/` is the Xbox app, driven by
  the controller's D-pad, in a UWP shell in `shells/xbox/`. What the apps
  share is in `src/shared/`.
- The apps talk only to a Rabbit Ears server, through its REST API, using the
  server's JavaScript core package, `@rabbit-ears/core`: the typed API client
  generated from the server's spec, and the domain logic every JavaScript
  client shares. Every read goes to the API, as in the web and Roku clients;
  nothing is kept on the device but the sign-in.
- The apps are built against one server release: the core package's version,
  whose spec `openapi.yaml` is, with its watch step cases in
  `test/resources/watch-step.json`. A test fails when they disagree, or when
  the app calls an operation the spec lacks. `make core VERSION=<v>` moves all
  three to another release.
- The server's API answers only its own origin, and the bundled page has
  another, so on an Xbox the page hands each API and image request to the
  shell, which makes it natively (`src/shared/platform/host.ts`). Video
  streams, which the server opens to every origin under a stream key, load
  in the page directly. The shell serves the page from
  `http://app.rabbit-ears.internal/`: an https page could not load the
  server's plain-http media on the LAN.
- The Xbox cannot browse the network for servers, so the server's address is
  typed. A TV is signed in with a code an adult approves on another device, or
  with a password.
- `make build` writes the web app to `dist/` with the version stamped in. On
  Windows, `make package-xbox` packages it in the shell into `build/xbox/`.
- `make screenshots` writes the store screenshots in `screenshots/xbox/` at
  1920x1080 in headless Chromium, signed in to the demo server.
- The version is `M.m.N`: `M.m` from `package.json`'s `version`, which only
  the owner raises, and `N`, the commit count, which the build stamps and
  never commits. The Xbox package's version is `M.m.N.0`.
- `make deploy` tags `origin/main` `v<M.m.N>` once CI is green there. The
  tag's release job attaches the Xbox packages to the GitHub release, with the
  `changelog-xbox.json` changes since the previous tag as its notes.

------------------------------------------------------------------------
## Requirements
- `make`, Node 24 and `curl`.
- `make package-xbox`: Windows with Visual Studio's Universal Windows
  Platform workload and PowerShell 7; CI runs it.
- `make screenshots`: `.envrc.local` from `.envrc.local.sample`, loaded by
  direnv.
- An Xbox in Developer Mode to run a sideloaded package.
- `make deps` installs the rest.

------------------------------------------------------------------------
## Repository
- `src/shared/` models, the shell bridge and helpers every app uses.
- `src/xbox/` the Xbox app's D-pad shell and screens.
- `shells/xbox/` the Xbox app's UWP shell and its packaging script.
- `test/` Vitest suites, run in jsdom.
- `scripts/` spec, screenshot and release tooling.


------------------------------------------------------------------------
*End of README*
