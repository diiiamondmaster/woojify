# Woojify

# [Download the latest release](https://github.com/diiiamondmaster/woojify/releases)

Grab **`woojify-vX.X.X-win-x64.zip`** from the Releases page - just the
runnable files, no git needed. Extract the **`Woojify`** folder anywhere
writable (Desktop is fine, not Program Files) and double-click
**`Woojify.exe`**. If it ever fails to start, run **`Woojify-Debug.bat`**
(same folder) - it shows the error on screen and writes a report to
`%APPDATA%\Woojify\crash.txt`.

*woo-jif-eye, verb - to convince a stereo audio device it is a full haptic vest.*

---

Woojify turns a **Woojer Vest Edge** into an approximation of a true
event-driven haptic vest. It stands in for the **bHaptics Player** on your
PC (the local protocol nearly every VR haptic integration already speaks),
converts incoming game haptics into carefully synthesized low-frequency
stereo audio, and streams that to your vest over its Bluetooth audio link.
Your headphones keep the game sound; the vest gets pure haptic signal.

- **No new hardware, no wires** - works with plain Windows Bluetooth
- **Event-driven, not audio guessing** for the games you care about
- 6-zone direction model (chest L/R, side L/R, back L/R) with a guided
  **calibration wizard**
- **Audio fallback mode** covers literally any game or app
- One-click **updates pulled straight from GitHub Releases** inside the app

---

## Quick start (3 minutes)

1. **Pair the vest**: Windows Settings > Bluetooth > pair the Woojer Vest
   Edge. It appears as a stereo audio device.
2. **Run Woojify.exe**, open **Audio Setup**:
   - pick the vest in *Vest output device*
   - set buffer to *Balanced (40 ms)* and press **Start**
   - your headphones stay on their own device - Woojify only feeds the vest
3. Press **Left tone** / **Right tone** to confirm you feel each side.
4. Launch a supported game (see below). The Dashboard shows the game
   connect and events flowing within seconds.

For mod-supported games, open the **Games** page - it detects your Steam
library and walks you through the one-time mod install per game.

## Where the haptic data comes from

| Source | What you get |
| --- | --- |
| **bHaptics stand-in** (built in) | Any bHaptics-native game or community mod believes it is talking to a TactSuit and streams exact zone/intensity/timing data to Woojify |
| **Audio fallback** (built in) | Any game at all: bass transients, stereo direction, rumble detected from your game audio |
| **OSC** (built in, port 9000) | `/woojify/zone/BackRight 0.8 150` - one-liner haptics for VRChat avatars, scripts, streamer tools |

## Your games (researched 2026-12)

| Game | Path | Status |
| --- | --- | --- |
| Blade & Sorcery | native bHaptics | works day one |
| Vertigo 2 | native bHaptics | works day one |
| UNDERDOGS | native bHaptics | works day one |
| Hellsweeper VR | native bHaptics | works day one |
| BONELAB | community mod (MelonLoader) | guided install |
| Skyrim VR | community mod (Nexus 24486) | guided install |
| Half-Life: Alyx | official bHaptics community mod | guided install |
| No Man's Sky | community mod (NMSpy) | guided install |
| Until You Fall | community mod (MelonLoader) | guided install |
| Broken Edge | community mod (MelonLoader) | guided install |
| Thief VR: Legacy of Shadow | community mod (MelonLoader) | guided install |
| Skydance's BEHEMOTH | community mod (floh-bhaptics) | guided install; audio fallback as backup |
| The Wizards - Dark Times: Brotherhood | audio fallback (no hook found yet) | works today, less precise |
| Compass | audio fallback | works today, less precise |
| Minecraft (VR or flat) | audio fallback | works today; dedicated mod on roadmap |

Details and links for every mod: [docs/GAME-INTEGRATION.md](docs/GAME-INTEGRATION.md)

## How it works

```
game (bHaptics SDK/mod) ──WebSocket──► Woojify (ws://localhost:15881)
any game's audio ──loopback DSP──────►        │
VRChat/scripts ──────OSC udp:9000───►         │
                                              ▼
                                    event bus -> 6-zone mapper
                                              ▼
                                    haptic synthesizer
                                    (carriers, envelopes, AM texture,
                                     stereo pan per zone, limiter)
                                              ▼
                              vest Bluetooth audio device (WASAPI)
```

Full internals: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) -
calibration: [docs/CALIBRATION.md](docs/CALIBRATION.md) -
latency truth: [docs/LATENCY.md](docs/LATENCY.md)

## Troubleshooting

Vest not in the device list, haptics feel late, port conflicts with the
real bHaptics Player, a game connects but nothing happens:
[docs/TROUBLESHOOTING.md](docs/TROUBLESHOOTING.md)

## Building from source

Requires the .NET 8 SDK (Windows build works from Windows or Linux):

```
dotnet test                                 # all suites: core pipeline + app UI smoke tests
dotnet publish src/Woojify.App -c Release -r win-x64 --self-contained -o out
```

The headless harness can run the whole pipeline without Windows:
`dotnet run --project src/Woojify.Headless -- selftest`

## License

MIT. The bHaptics protocol implementation is an independent, tolerant
re-implementation based on publicly documented SDK behavior; Woojer is a
trademark of its respective owner; this project is not affiliated with
Woojer Ltd. or bHaptics Inc.
