# Architecture

```
src/
  Woojify.Core/            cross-platform core (net8.0) - all logic, all tests
    Haptics/               event model, 6-zone map, profiles, voice synth engine
    Protocol/              bHaptics player stand-in (HTTP+WS on 15881),
                           tolerant JSON protocol parser, pattern registry
    Audio/                 WAV sink/reader, audition pack generator
    AudioFallback/         loopback DSP analyzer (onsets, stereo bias, bass)
    Osc/                   minimal OSC 1.0 server
    Games/                 game catalog (15 targets) + Steam library locator
    Update/                GitHub Releases client, version compare, update staging
    Runtime/               WoojifyRuntime: wires connectors -> engine -> sink
    Diagnostics/           SelfTest: the same 13 checks everywhere (see TESTING.md)
  Woojify.App/             Avalonia desktop app (net8.0-windows)
    Services/              AppSettings, AudioHost (WASAPI via NAudio), AppServices
    Views/                 Dashboard, Games, Tune, Calibrate, Audio, Updates, Diagnostics
  Woojify.Headless/        CLI harness: selftest | demo | simulate
tests/
  Woojify.Tests/           xUnit suite (30+ tests incl. full pipeline over real WS)
```

## Data flow

1. **Ingestion** - a game or mod connects to `ws://localhost:15881`
   (WebSocket) or posts JSON. `BhapticsServer` accepts the connection,
   `BhapticsProtocol.Parse` turns the payload into zone events with a
   deliberately tolerant parser (case-insensitive keys, object-or-array
   ops, 0..1 or 0..100 intensity, unknown keys degrade to a soft pulse
   instead of silence). OSC and the audio analyzer feed the same bus.
2. **Mapping** - bHaptics' 20+20 motor grid (or body-space points) folds
   onto the Woojer's 6 zones with intensity gradients for cross-talk
   (outer columns also tickle the sides, etc.). Non-vest devices (head,
   arms, hands, feet) fold onto the nearest zones.
3. **Synthesis** - one voice per event: sine carrier at the zone's
   frequency, attack/hold/release envelope, optional AM "texture", stereo
   pan weights per zone, master gain, soft limiter, DC blocker. The
   render path is allocation-free (pre-allocated voice pool, LUT sine).
4. **Output** - the desktop app drives WASAPI shared-mode output
   (event-synced, 20/40/80 ms buffers) to the vest's Bluetooth audio
   endpoint. Headless/CI drive a WAV sink instead - same engine code.

## Design rules that came from the constraints

- **Never crash on input**: every protocol message is parsed defensively;
  failures increment a counter and show up on the Diagnostics page.
- **Never silent**: unknown keys still produce a fallback thump.
- **One engine everywhere**: the app, the headless harness and CI run the
  identical core, so "works in tests" means "works on your vest's audio
  channel" as closely as we can verify without wearing it.
- **Testable by construction**: audio render is pure math over float
  arrays; protocol parsing is pure JSON -> events; Steam detection parses
  fixture files; the updater runs against a fake GitHub API.

## The update system

The app checks `api.github.com/repos/diiiamondmaster/woojify/releases`,
downloads the zip asset, stages it under `<app>\..\.woojify-staging\`,
writes a PowerShell apply script (waits for the app to exit, swaps the
folder via a backup, relaunches), and runs it on your confirmation. The
repo keeps exactly one release live, so "Download" always means "the
newest thing".
