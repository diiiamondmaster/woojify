# Calibration

## The problem being solved

The Woojer Vest Edge is a stereo audio device. There is no per-driver API
(Woojer support: "The Vest Edge doesn't have an SDK... play low-frequency
sounds to this sound card and experience haptic effects"). What we control:

- **left/right audio channel** - maps to left/right drivers
- **frequency content** - the vest's DSP hands different frequency bands to
  different drivers (front drivers favor higher bands, the back favors deep
  bass; exact behavior is undocumented and firmware-dependent)
- **amplitude and envelope** - perceived intensity and character

Woojify's default model: chest zones on 85 Hz carriers panned hard
left/right, side zones on 60 Hz panned 70/30, back zones on 45 Hz at 86/14.
That default is deliberately conservative - it produces clean left/right
separation on every vest tested in research.

## The wizard

Calibrate page > **Start calibration**. For each of the 6 zones Woojify
plays a 700 ms probe tone aimed at that zone; you report where you actually
felt it by pressing the matching button. At the end:

- Probes that landed on target confirm the model.
- Probes that landed elsewhere steer that zone's pan and carrier 30% toward
  where you actually felt it. Re-run the wizard to converge further.

The result saves as the **Calibrated** profile. Tuning > *Save profile*
persists it. Nothing is overwritten - Default stays one click away.

## Manual tuning

Tuning page: per-zone gain, carrier frequency (20-200 Hz), and pan;
per-category gains (gunfire, impact, magic, ambience...); global master
gain, intensity gamma and threshold. Every slider has a Test button that
fires a live example.

## What "direction" realistically means

A 40-motor TactSuit can put a dot on any motor. The Woojer gives us 6
drivers addressed indirectly, so Woojify creates direction from:

1. **Lateral panning** - strongest, most reliable axis.
2. **Adjacent-zone intensity gradients** - a hit "from the front-left"
   fires chest-L at full strength plus side-L at 35%: the brain reads the
   energy gradient as a point source.
3. **Carrier-band separation** - chest (85 Hz) vs back (45 Hz) helps
   front/back feel distinct when the vest's DSP cooperates; calibration
   refines this per vest.
4. **Timing** - bHaptics patterns often encode motion as staggered motor
   sweeps; those survive the downmap as staggered zone events.

## Audition pack

Diagnostics > **Open audition pack** generates WAVs of exactly what the
vest receives (zone tour, gunfire, impact, heartbeat, magic, rumble,
sweep, full firefight, calibration probes). Play them to the vest from any
player to compare effect characters or to check L/R wiring without a game.
