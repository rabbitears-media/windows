# Rabbit Ears for Windows
The Xbox and Windows desktop apps for
[Rabbit Ears](https://github.com/rabbitears-media/server), a self-hosted
open-source media server. They are for anyone who runs a Rabbit Ears server or
is invited to one.

------------------------------------------------------------------------
## How It Works
- Each app is a TypeScript and React web app in a thin native shell that
  shows it in a WebView2: `src/xbox/` is the Xbox app, driven by the
  controller's D-pad, full screen in a UWP shell in `shells/xbox/`;
  `src/desktop/` is the desktop app, for mouse, keyboard and touch, in a
  WinUI 3 window in `shells/desktop/`. What the apps share is in
  `src/shared/`.
- The apps talk only to a Rabbit Ears server, through its REST API, using the
  server's JavaScript core package, `@rabbit-ears/core`: the typed API client
  generated from the server's spec, and the domain logic every JavaScript
  client shares. Every read goes to the API, as in the web and Roku clients;
  nothing is kept on the device but the sign-in (with its account and
  profiles as last read), the profile last used here, and the last server's
  address.
- The apps are built against one server release: the core package's version,
  whose spec `openapi.yaml` is, with its watch step and possessive cases in
  `test/resources/`. A test fails when they disagree, or when the app calls
  an operation the spec lacks. `make core VERSION=<v>` moves them all to
  another release.
- The server's API answers only its own origin, and the bundled page has
  another, so the page hands each API request to the shell, which makes it
  natively (`src/shared/platform/host.ts`). The page loads the server's
  images itself, and the shell adds the device's token to those requests
  alone. Video streams, which the server opens to every origin under a
  stream key, load in the page directly. The shells serve the page from
  `http://app.rabbit-ears.internal/`: an https page could not load the
  server's plain-http media on the LAN. Page and shells change their messages
  together.
- The Xbox cannot browse the network for servers, so the server's address is
  typed. A TV is signed in with a code an adult approves on another device, or
  with a password.
- `make build` writes the web app to `dist/` with the version stamped in. On
  Windows, `make package-xbox` and `make package-desktop` package it in each
  shell, into `build/xbox/` and `build/desktop/`. Without the
  `WINDOWS_SIGNING_PFX_BASE64` and `WINDOWS_SIGNING_PFX_PASSWORD` secrets, a
  sideload package is signed with a throwaway certificate for its manifest's
  Publisher.
- `make screenshots` writes the store screenshots in headless Chromium, signed
  in to the demo server: `screenshots/xbox/` at 1920x1080 and
  `screenshots/windows/` at 1440x900.
- The version is `M.m.N`: `M.m` from `package.json`'s `version`, which only
  the owner raises, and `N`, the commit count, which the build stamps and
  never commits. The packages' version is `M.m.N.0`.
- `make deploy` tags `origin/main` `v<M.m.N>` once CI is green there. The
  tag's release job attaches both apps' sideload packages to the GitHub
  release, and each app's Store package once its `Package.appxmanifest` has
  the Partner Center product identity, with the `changelog-xbox.json` and
  `changelog-windows.json` changes since the previous tag as its notes.

------------------------------------------------------------------------
## Requirements
- `make`, Node 24 and `curl`.
- `make package-xbox`: Windows with Visual Studio's Universal Windows
  Platform workload and PowerShell 7; CI runs it.
- `make package-desktop`: Windows with the .NET 10 SDK, the Windows SDK and
  PowerShell 7; CI runs it.
- `make screenshots`: `.envrc.local` from `.envrc.local.sample`, loaded by
  direnv.
- An Xbox in Developer Mode to run a sideloaded Xbox package.
- `make deps` installs the rest.

------------------------------------------------------------------------
## Repository
- `src/shared/` models, the shell bridge and helpers every app uses.
- `src/xbox/` the Xbox app's D-pad navigation and screens.
- `src/desktop/` the desktop app's window layout and pages.
- `shells/xbox/` the Xbox app's UWP shell and its packaging script.
- `shells/desktop/` the desktop app's WinUI 3 shell and its packaging
  script.
- `test/` Vitest suites, run in jsdom.
- `scripts/` spec, screenshot and release tooling.


------------------------------------------------------------------------
*End of README*
