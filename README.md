# Rabbit Ears for Windows
The Xbox and Windows desktop apps for
[Rabbit Ears](https://github.com/rabbitears-media/server), a self-hosted
open-source media server. They are for anyone who runs a Rabbit Ears server or
is invited to one.

------------------------------------------------------------------------
## How It Works
- Each app is a native XAML app on .NET 10 with pages of its own:
  `desktop/` is the desktop app, a WinUI 3 (Windows App SDK) window for
  mouse, keyboard and touch; `xbox/` is the Xbox app, a UWP app on modern
  .NET compiled ahead of time, full screen and driven by the controller.
- Everything below the pages is shared, in plain .NET class libraries that build
  and test on macOS and Linux: `shared/RabbitEars.Api` is the API client Kiota
  generates from the server's spec, `openapi.yaml`, and `shared/RabbitEars.Core`
  holds the server connection, sign-in, the replica and its sync, the view model
  of every screen, playback logic and downloads. The pages bind to those view
  models, and their code-behind only connects platform events.
  `shared/RabbitEars.Windows` holds the Windows pieces both apps use: settings
  and credential storage and the players on `Windows.Media`. `shared/Xaml/`
  holds the theme and page plumbing both apps compile in.
- The apps talk only to a Rabbit Ears server, through its REST API. Signed
  in, each keeps a replica of the server's data for its household in
  `shared/RabbitEars.Core/Sync/`: a SQLite file that follows the server's sync
  changes while a profile browses in the foreground, and a queue of this
  device's changes, which the server replays in order. It lives in the app's
  data, `LocalFolder\Replica` on the desktop and `LocalCacheFolder\Replica`
  on the Xbox, with the last Me and the artwork fetched, so a launch the
  server does not answer opens on the kept Me, at Who's watching or the
  profile last browsing, and kept artwork shows while the server can't send
  it. Sign-out deletes it after a last try at sending what is unsent; Reset
  deletes it at once.
- Screens read the replica, not the API, and follow only its changes to what
  they show. A change made here is applied to the replica at once and
  queued; the queue is sent when the server answers. What the server alone
  can do (playback, tuning a station, smart rules, accepting a friend, Requests
  for titles outside the library) stays a request, and turns off while the
  last request got no answer. Playback
  sessions and Watch Together still follow the server's live events.
- On the desktop, a title, album, show or playlist can be downloaded from
  its More menu into `LocalFolder\Downloads`. A downloaded title plays with
  the server unreachable, its progress queued like any change, and while the
  server is known to be unreachable the library lists show only what is
  downloaded. The Xbox does not download.
- Besides the replica, the device keeps only the server's address, name and
  pinned certificate key, the device token in the system's credential store,
  the plain-http servers the person chose, which profile to open and whether
  to skip its PIN, each profile's view choices (sorts, the music and YouTube
  tab, the player's volume), and the desktop window's place.
- Video plays in the platform player, `Windows.Media`'s `MediaPlayer`:
  direct play, or HLS with MPEG-TS segments, as Windows' adaptive streaming
  does not play fragmented MP4 HLS, with subtitles as WebVTT sidecars. Music
  plays in a second `MediaPlayer` the signed-in shell owns, so it carries on
  from screen to screen and answers the system media controls; a video
  pauses it.
- The apps are built against one server release: `openapi.yaml`, with its
  watch step and possessive cases in `shared/RabbitEars.Core.Tests/Resources/`
  and its recorded answers in `shared/RabbitEars.Core.Tests/Contract/`. A test
  fails when `ClientInfo.ApiVersion` disagrees with the spec, and `make check`
  fails when the generated client does. `make spec VERSION=<v>` moves them
  all to another release.
- Credits lists the open-source packages both apps ship, with their
  licenses, from `shared/RabbitEars.Core/Settings/open-source.json`.
  `make licenses` rewrites it from the apps' restored packages, and
  `make check` fails when it is stale.
- `make check` builds and tests `shared/` on any OS. On Windows,
  `make package-xbox` and `make package-desktop` build and package each app,
  into `build/xbox/` and `build/desktop/`; CI does both on every push to
  `main`. Without the `WINDOWS_SIGNING_PFX_BASE64` and
  `WINDOWS_SIGNING_PFX_PASSWORD` secrets, a sideload package is signed with a
  throwaway certificate for its manifest's Publisher.
- The version is `M.m.N`: `M.m` from `version.json`, which only the owner
  raises, and `N`, the commit count, which the build stamps and never
  commits. The packages' version is `M.m.N.0`.
- `make deploy` tags `origin/main` `v<M.m.N>` once CI is green there. The
  tag's release job attaches both apps' sideload packages to the GitHub
  release, and each app's Store package once its `Package.appxmanifest` has
  the Partner Center product identity, with the `changelog-xbox.json` and
  `changelog-windows.json` changes since the previous tag as its notes.

------------------------------------------------------------------------
## Requirements
- `make`, the .NET 10 SDK or newer, Python 3, Ruby and `curl`.
- `make package-xbox`: Windows with Visual Studio 2026's Universal Windows
  Platform workload and PowerShell 7; CI runs it.
- `make package-desktop`: Windows with the .NET 10 SDK, the Windows SDK and
  PowerShell 7; CI runs it.
- An Xbox in Developer Mode to run a sideloaded Xbox package.
- `make deps` installs the rest.

------------------------------------------------------------------------
## Repository
- `shared/RabbitEars.Api/` the generated API client.
- `shared/RabbitEars.Core/` everything below the views.
- `shared/RabbitEars.Core.Tests/` xUnit tests, against servers in memory.
- `shared/RabbitEars.Windows/` storage and players on Windows APIs.
- `shared/Xaml/` the theme and page plumbing both apps compile in.
- `desktop/` the desktop app and its packaging script.
- `xbox/` the Xbox app and its packaging script.
- `scripts/` spec, code generation and release tooling.
- `screenshots/` store screenshots.


------------------------------------------------------------------------
*End of README*
