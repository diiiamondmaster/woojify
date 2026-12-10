using Woojify.Core.Haptics;

namespace Woojify.Core.AudioFallback;

/// <summary>Universal safety net: analyze arbitrary game audio (captured via
/// WASAPI loopback) and derive haptic events from bass energy, transients and
/// stereo position. Pure DSP - testable with synthetic signals on any OS.</summary>
public sealed class AudioAnalyzer
{
    private readonly HapticEngine _engine;
    private readonly float[] _window = new float[WindowFrames * 2];
    private int _windowFill;
    private float _avgEnergy = 0.001f;
    private long _frameClock;
    private long _lastOnsetFrame;
    private float _lastSustainedAt;

    private const int WindowFrames = 480;  // 10 ms at 48k
    private const float OnsetFactor = 2.2f;
    private const int MinOnsetGapMs = 70;  // event rate limit
    private const float BassRiseFactor = 1.5f;

    public float Sensitivity { get; set; } = 1.0f;   // user gain
    public float MaxEventsPerSecond { get; set; } = 12f;
    public bool EmitAmbience { get; set; } = true;

    public AudioAnalyzer(HapticEngine engine, int sampleRate = 48000)
    {
        _engine = engine;
        SampleRate = sampleRate;
    }

    public int SampleRate { get; set; }
    public long EventsEmitted { get; private set; }

    /// <summary>Feed a block of interleaved stereo samples from loopback capture.</summary>
    public void Feed(float[] buffer, int frames)
    {
        int i = 0;
        while (i < frames)
        {
            int take = Math.Min(frames - i, WindowFrames - _windowFill);
            Array.Copy(buffer, i * 2, _window, _windowFill * 2, take * 2);
            _windowFill += take;
            i += take;
            if (_windowFill == WindowFrames)
            {
                AnalyzeWindow();
                _windowFill = 0;
            }
        }
    }

    private void AnalyzeWindow()
    {
        _frameClock += WindowFrames;
        float eL = 0, eR = 0;
        float lowL = 0, lowR = 0;
        float lp = 0;
        const float lpCoef = 0.86f; // ~110 Hz one-pole at 48k

        for (int f = 0; f < WindowFrames; f++)
        {
            float l = _window[f * 2], r = _window[f * 2 + 1];
            eL += l * l; eR += r * r;
            lp += lpCoef * (l - lp);
            lowL += lp * lp;
            lp += lpCoef * (r - lp);
            lowR += lp * lp;
        }

        float energy = (eL + eR) / (2 * WindowFrames);
        float bass = (lowL + lowR) / (2 * WindowFrames);
        float total = MathF.Sqrt(energy);
        float stereoBias = eL + eR > 1e-9f ? (eL - eR) / (eL + eR) : 0f; // -1 left .. +1 right

        // Slow-moving average so sustained states (music bed) become the
        // baseline and sudden bursts still register as onsets.
        _avgEnergy = 0.97f * _avgEnergy + 0.03f * energy;

        long nowMs = _frameClock * 1000L / SampleRate;
        long minGap = (long)(1000f / MathF.Max(1f, MaxEventsPerSecond));
        long lastMs = _lastOnsetFrame * 1000L / SampleRate;
        bool rateOk = _lastOnsetFrame == 0 || nowMs - lastMs >= minGap;

        // Transient onset: energy jumps well above the running average.
        if (rateOk && energy > _avgEnergy * OnsetFactor && total > 0.01f * Sensitivity)
        {
            _lastOnsetFrame = _frameClock;
            float intensity = Math.Clamp(MathF.Sqrt(bass / MathF.Max(energy, 1e-9f)) * MathF.Log2(1f + total * 30f) * 0.45f * Sensitivity, 0.15f, 1f);
            EmitFromStereo(stereoBias, intensity, EventCategory.Impact, durationMs: 120);
            _lastSustainedAt = 0;
        }
        // Sustained bass: continuous rumble (ambience).
        else if (EmitAmbience)
        {
            float bassLevel = MathF.Sqrt(bass);
            if (bassLevel > 0.05f)
            {
                _lastSustainedAt = bassLevel;
                if ((_frameClock * 1000 / SampleRate) % 500 < WindowFrames * 1000 / SampleRate)
                    EmitFromStereo(stereoBias, Math.Clamp(bassLevel * 0.6f * Sensitivity, 0.05f, 0.5f), EventCategory.Ambience, durationMs: 450);
            }
            else if (_lastSustainedAt > 0f)
            {
                // Bass trail: soft back thump as it fades.
                _lastSustainedAt *= 0.5f;
                if (_lastSustainedAt < 0.05f) _lastSustainedAt = 0;
            }
        }
    }

    private void EmitFromStereo(float bias, float intensity, EventCategory cat, int durationMs)
    {
        // bias -1 (left) .. +1 (right); y position unknown from audio -> use sides/back.
        Zone a, b;
        if (bias < -0.15f) { a = Zone.BackLeft; b = Zone.FrontLeft; }
        else if (bias > 0.15f) { a = Zone.BackRight; b = Zone.FrontRight; }
        else { a = Zone.BackLeft; b = Zone.BackRight; }

        float frontShare = MathF.Abs(bias) > 0.15f ? 0.5f : 0.25f;
        _engine.Submit(new HapticEvent(a, intensity, durationMs, cat));
        if (frontShare > 0f)
            _engine.Submit(new HapticEvent(b, intensity * frontShare, durationMs, cat));
        EventsEmitted++;
    }
}
