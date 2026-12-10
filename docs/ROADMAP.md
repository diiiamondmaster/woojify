# Roadmap

Shipped in v1.0:

- bHaptics player stand-in (WebSocket + HTTP on 15881, tolerant parser)
- 6-zone haptic engine with per-zone carriers, envelopes, AM texture,
  stereo pan model, soft limiter
- bHaptics 20+20 motor grid downmap, path points, registered pattern
  replay, device folding (head/arms/hands/feet)
- Audio fallback analyzer (loopback DSP: onsets, stereo bias, bass rumble)
- OSC server (UDP 9000)
- Desktop app: dashboard with live body monitor, game wizards with Steam
  detection and mod-zip installer, visual tuning, calibration wizard,
  audio setup with latency tap test, GitHub-driven self-update
- Headless harness, audition pack, 30+ automated tests, CI on
  Windows + Linux

Planned next:

1. **OpenXR API layer** (v1.1) - a thin C++ OpenXR layer that intercepts
   controller haptics in ANY OpenXR game and forwards them with hand
   context; covers titles with no bHaptics path at all (Behemoth without
   its mod, Compass, The Wizards: Brotherhood) with event-quality data
   instead of audio analysis.
2. **Minecraft bridge** (v1.2) - a Fabric mod that sends damage, block
   events, positions and entity hits with real direction data (also for
   Vivecraft).
3. **Thunderstore auto-install** for MelonLoader mods (BONELAB and others)
   to remove the manual Nexus download step where licensing allows.
4. **Pattern designer import** - full bHaptics Designer timeline fidelity
   (currently approximated to zone/timing/intensity).
5. **Profile sharing** - one-click import from a community preset folder
   in this repo.
6. **Tray icon + start minimized** polish.
7. **aptX Low Latency setup guide** in-app with a dongle checker.

Research notes that shaped this plan live in the repo history and the
docs: the vest is a stereo audio device (no per-driver SDK - Woojer
support's own words), frequency + stereo positioning both matter, and the
bHaptics local protocol is the ecosystem's de-facto event standard.
