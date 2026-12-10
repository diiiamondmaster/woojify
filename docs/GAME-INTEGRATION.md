# Game integration guide

Woojify gets haptic data from three sources. Every game on the list below
has a verified path as of December 2026.

## How the bHaptics stand-in works

Every bHaptics-native game and nearly every community haptic mod connects
to the bHaptics Player at `ws://localhost:15881` and sends JSON frames
(`Submit` > `Frame` > `DotPoints`, or registered pattern keys). Woojify
listens on that exact port and speaks that exact protocol, so games treat
Woojify as the player and deliver their full haptic event stream: zone,
intensity and timing. Nothing is installed inside the game for native
titles - they just start talking to us.

**Important:** if the real bHaptics Player is running, it fights over port
15881. Close it (and its tray icon) before using Woojify.

## The 15 target games

### Native bHaptics (zero install)

| Game | Notes |
| --- | --- |
| **Blade & Sorcery** | Full integration incl. enemy melee/ranged/spell damage. If the native link ever breaks, community mod: Nexus `bladeandsorcery/mods/2301`. |
| **Vertigo 2** | Built into the game (SteamVR build). |
| **UNDERDOGS** | Native; mech impacts, grappling, engine rumble. |
| **Hellsweeper VR** | Native; combat, spell casting. |

### Community mod (guided install)

Woojify's Games page detects the game in your Steam libraries and gives
you the steps; the summary:

| Game | Mod | Framework | Link |
| --- | --- | --- | --- |
| **BONELAB** | bHaptics integration for BONELAB | MelonLoader | https://www.nexusmods.com/bonelab/mods/222 (also Thunderstore `Bonelab_bHaptics`) |
| **Skyrim VR** | bHaptics Tactsuit for Skyrim VR | see mod page | https://www.nexusmods.com/skyrimspecialedition/mods/24486 |
| **Half-Life: Alyx** | official bHaptics community project | VScript (built into Alyx) | https://github.com/bhaptics/bhaptics-half-life-alyx (also Nexus `halflifealyx/mods/6`) |
| **No Man's Sky** | NoMansSky_bhaptics_NMSpy | NMSpy (memory-reading Python) | https://github.com/floh-bhaptics/NoMansSky_bhaptics_NMSpy |
| **Until You Fall** | bHaptics integration | MelonLoader | https://www.nexusmods.com/untilyoufall/mods/1 |
| **Broken Edge** | bHaptics integration | MelonLoader | https://www.nexusmods.com/brokenedge/mods/1 |
| **Thief VR: Legacy of Shadow** | bHaptics integration (16 events) | MelonLoader 0.7.2+ | https://www.nexusmods.com/thiefvr/mods/1 |
| **Skydance's BEHEMOTH** | floh-bhaptics integration | see project | https://github.com/floh-bhaptics/floh-bhaptics |

Install flow for MelonLoader mods: install MelonLoader into the game
folder (its installer is a wizard), download the mod zip, then use
Woojify's **Games > Install mod zip...** button which drops the files into
the game's `Mods` folder. Launch the game - the Games page and Dashboard
show it connect.

### Audio fallback (no hook yet)

| Game | Why | Notes |
| --- | --- | --- |
| **The Wizards - Dark Times: Brotherhood** | No bHaptics integration found (checked 2026-12) | Enable Audio Fallback on the Audio Setup page; watch for a bHaptics patch (Carbon Studio has supported TactSuit before) |
| **Compass** (Trebuchet, 2026) | No haptics hooks announced | Audio fallback gives wind, boost, crash effects |
| **Minecraft** (VR via Vivecraft or flat) | No bHaptics mod exists | Audio fallback covers explosions, damage, minecarts, weather. A dedicated Vivecraft/Fabric bridge mod is on the roadmap |

Audio fallback setup: Audio Setup page > enable the toggle > pick the
device your headphones play on. Adjust Sensitivity to taste (start at
1.0). Transients become impacts on the side they are panned to; sustained
bass becomes ambient rumble on the back zones.

## OSC (bonus)

Woojify listens on UDP 9000 for:

```
/woojify/zone/BackRight 0.8 150   # zone, intensity 0..1, duration ms
/woojify/test                     # all-zone test pulse
```

Works from VRChat avatar scripts (OSC), TouchDesigner, Max, python, etc.

## Troubleshooting a silent game

1. Dashboard > *bHaptics stand-in* must say **running** (port 15881).
2. Is the real bHaptics Player still running in the tray? Close it.
3. Launch the game; the Dashboard *Games connected* list should name it
   within seconds. If it never connects, the mod is missing or broken -
   reinstall per the links above.
4. If the game connects but nothing is felt: Diagnostics > *Run
   self-tests*, and check the parse-failure counter. If it grows, open the
   log and send `%APPDATA%\Woojify\woojify.log` with a bug report - a
   new message shape is usually a one-day fix.
