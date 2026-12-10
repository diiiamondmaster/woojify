# Troubleshooting

## The app does not start at all

1. **Run `Woojify-Debug.bat`** (in the same folder as Woojify.exe). It
   attaches a console, shows the startup log and any fatal error on
   screen, and keeps the window open.
2. **Check `%APPDATA%\Woojify\crash.txt`** - every fatal startup error is
   written there with a full stack trace. Include it in any bug report.
3. **Windows SmartScreen / antivirus**: unsigned downloads from the
   internet can be blocked or silently quarantined. If a "Windows
   protected your PC" dialog appears, choose "More info" > "Run anyway".
   If your antivirus removed the exe, restore it and add an exclusion for
   the folder.
4. **Extract the WHOLE folder**, do not run Woojify.exe from inside the
   zip, and do not install into Program Files (the updater needs write
   access).
5. If `crash.txt` mentions the **bHaptics stand-in port (15881)**, close
   the real bHaptics Player (tray icon too) and start again.

## The vest does not appear in the device list

- Windows Settings > Bluetooth: pair the Vest Edge, then check it shows in
  Sound settings as a playback device. If Windows lists it but the app
  does not, press Start again on the Audio Setup page (the list refreshes
  each time the page opens).
- A Bluetooth device that is paired but "connected" for some other profile
  (hands-free) can hide the stereo endpoint - toggle the vest off/on and
  reconnect.

## Haptics feel late

See [LATENCY.md](LATENCY.md). Short version: Audio Setup > Aggressive
(20 ms) buffer, re-pair the vest, measure with the Latency Tap Test.
Windows Bluetooth (SBC) alone adds 150-250 ms; the app's own share is
10-40 ms depending on buffer.

## "bHaptics stand-in: STOPPED" in the sidebar

Port 15881 is occupied - almost always the real **bHaptics Player**
running in the tray. Close it fully (right-click tray icon > exit). The
real player and Woojify cannot both answer on 15881.

## A game never shows up under "Games connected"

- Native titles (Blade & Sorcery, Vertigo 2, UNDERDOGS, Hellsweeper):
  make sure you run the SteamVR/PC build and that the bHaptics stand-in
  shows running before the game launches.
- Modded titles: the mod is missing or installed into the wrong folder.
  Games page > pick the game > follow the integration card. Use
  "Install mod zip..." so files land in `Mods` automatically.
- If the game connects but the parse-failure counter rises: send
  `%APPDATA%\Woojify\woojify.log` as a bug report - the raw payloads are
  in the file.

## Connected and counts rising, but nothing is felt

1. Audio Setup: is output **running** on the right device? Press Left
   tone - do you feel the left side? If right/left are swapped, flip the
   pan sliders on the Tuning page.
2. Tuning > Master gain > 0 and zone gains > 0.
3. Vest's own haptic intensity: turn it up on the vest's hardware
   controls.
4. Diagnostics > Run self-tests - everything green means the pipeline is
   provably producing signal on this PC.

## Left and right are swapped

Tuning page: set chest-L pan to 0.08 / chest-R to 0.92 (mirror) or simply
reverse the vest's L/R assignment. (Defaults: chest-L 0.92/0.08.)

## Front and back feel identical

Your vest's DSP may not separate bands the way the default model assumes.
Run the Calibrate wizard; if back probes keep landing on your chest,
steer the back carriers down (35-40 Hz) and chest up (90-100 Hz) manually
on the Tuning page, then re-test with the audition pack.

## Updates fail to download

The app pulls from GitHub Releases anonymously; corporate networks or
proxies can block api.github.com. The error text names the endpoint.

## Crash on startup

`%APPDATA%\Woojify\crash.txt` plus `woojify.log` - attach both to a bug
report. Deleting `%APPDATA%\Woojify\settings.json` resets all
configuration and fixes most corrupted-state cases.

## Where everything lives

- Settings, logs, audition pack: `%APPDATA%\Woojify\`
- Profiles: `%APPDATA%\Woojify\profiles\`
- Staged updates: `<extract-folder>\..\.woojify-staging\`
- Install the app in a writable folder (Desktop, Documents), **not**
  Program Files - the self-updater needs write access to its own folder.
