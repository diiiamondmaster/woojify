# Latency: the honest numbers

## Where time goes

| Stage | Typical cost | Controllable? |
| --- | --- | --- |
| Woojify event -> audio buffer | 10-40 ms (buffer setting) | yes (Aggressive = 20 ms) |
| Windows Bluetooth stack (SBC) | 150-250 ms | somewhat (see below) |
| Vest DSP | small (designed for media sync) | no |

Woojify's own pipeline adds single-digit milliseconds; the radio link is
the whole story. This matches the wider ecosystem: RTINGS measures plain
SBC above 100 ms, soundguys/feasycom put aptX Low Latency around 32-40 ms,
and Woojer's own FAQ says the vest "has the same small delay as any
Bluetooth headset" and recommends the 3.5 mm cable when latency matters.

## What you can do

1. **Buffer setting** (Audio Setup): Aggressive 20 ms saves up to 60 ms
   over Safe. If crackle appears, go back to Balanced.
2. **Re-pair the vest** - a stale link can renegotiate to worse parameters.
3. **Keep the PC's BT antenna free** - other BT headphones/media sessions
   can degrade scheduling.
4. **Measure your real number** with the built-in Latency Tap Test
   (Audio Setup). It includes human reaction time (~200 ms), so:
   - under ~350 ms tap time = good link (you felt it nearly immediately)
   - 400-500 ms = typical Windows Bluetooth
   - consistently 600+ ms = investigate the stack (or the vest firmware)
5. **Wireless perfectionists**: the vest supports **aptX Low Latency**
   (verified in its spec: BT 5.0, Qualcomm 8675, aptX/LL/HD, SBC, AAC).
   Windows' built-in radio will not transmit aptX LL; a small USB
   transmitter (e.g. the Creative BT-W2/W3 line) drops the radio hop to
   ~40 ms and appears to Windows as its own speaker device - select it as
   the vest output in Woojify like any other device. This is optional;
   everything works without it, it just feels snappier.
6. **Wired (max precision)**: 3.5 mm from the PC to the vest, select the
   line-out device as the vest output. Zero radio latency - but wires.

## Why we do not try to "compensate"

Haptics must match what you see. You cannot delay your eyes, so latency
can only be minimized, never offset. That is why the app measures it and
optimizes its own slice instead of pretending it away.
