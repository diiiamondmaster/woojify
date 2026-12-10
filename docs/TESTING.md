# Testing strategy

The requirement was: nobody wears the vest to discover a broken build.
Woojify verifies itself in four layers before any human feels anything.

## 1. Unit + integration tests (xUnit, 30+)

Run on every push, on Windows **and** Linux CI:

- **Synthesizer**: rendered audio is checked numerically - Goertzel
  frequency detection confirms the carrier, channel RMS ratios confirm
  stereo separation per zone, envelope length windows, limiter ceiling
  never exceeded, DC offset bounded, intensity curve math.
- **Protocol**: dot frames, path points, case-tolerance, 0..100 vs 0..1
  intensity, register+replay, device folding (head/arms/feet), malformed
  JSON never throws, unknown keys produce fallback pulses.
- **Server**: real WebSocket clients (the same System.Net.WebSockets
  games use), concurrent connections, HTTP status endpoint, POST ops.
- **Runtime**: full pipeline test - a WebSocket client submits a frame,
  the engine renders to a WAV, the WAV is re-read and verified.
- **Updater**: runs against a fake GitHub API (injected HttpMessageHandler);
  version compare edge cases; staging + apply-script generation.
- **Steam**: VDF/ACF parsing on fixture files; catalog matching.
- **OSC**: encoder round-trip and UDP delivery into the engine.

Run locally: `dotnet test tests/Woojify.Tests`

## 1b. App UI smoke tests (Avalonia.Headless)

`tests/Woojify.App.Tests` boots the REAL application - `App.axaml` theme,
`MainWindow`, all seven page constructors, navigation, test-button wiring -
against Avalonia's headless platform on both Linux and Windows CI. This is
the launch-reproducer: v1.0.0 shipped a NullReferenceException in a page
constructor that killed the app before a window appeared; these tests now
fail the build for exactly that class of bug. They also assert that the
bHaptics stand-in is listening and that UI buttons really drive the engine.

Run locally: `dotnet test tests/Woojify.App.Tests`

## 2. Headless harness

`src/Woojify.Headless`:

```
dotnet run --project src/Woojify.Headless -- selftest
  -> the 13-check in-proc suite (same code the app's Diagnostics page runs)

dotnet run --project src/Woojify.Headless -- demo <folder>
  -> renders the audition WAV pack; verify WAVs numerically

dotnet run --project src/Woojify.Headless -- simulate scenario.json out.wav
  -> boots the REAL server on a test port, connects a REAL WebSocket
     client, replays a scripted timeline (bhaptics payloads + direct
     events), renders to WAV and prints verification numbers
```

Scenario format (see below) is JSON:
`{"sampleRate":48000,"timeline":[{"atMs":100,"action":"bhaptics","payload":{...}}]}`

## 3. In-app diagnostics (the same suite on your PC)

Diagnostics page > **Run self-tests** executes the identical 13 checks on
the user's machine - including a real WebSocket round-trip through
localhost - plus protocol statistics and a raw-payload log view. If a game
sends an unrecognized shape, the parse-failure counter and log line show it
immediately; the log file is designed to be attached to a bug report and
usually converts to support for that shape in one small parser change.

## 4. Audition pack (subjective check without a game)

Nine WAVs that are exactly what the vest receives: zone tour, gunfire
bursts, back impact, heartbeat, magic bloom, ambience, surround sweep, a
full mixed firefight, and L/R calibration probes. Play them to the vest
from any audio player - a 30-second sanity check of the whole synthesis
chain with zero setup.

## CI

`.github/workflows/ci.yml` runs on every push: build + full test suite on
windows-latest and ubuntu-latest, the headless self-test suite on both,
then publishes the win-x64 build and uploads it as an artifact. A green
run means: engine verified, protocol verified over real sockets, Windows
exe compiled and produced by the same GitHub runner that will publish
releases.
