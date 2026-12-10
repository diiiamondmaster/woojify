using System.Collections.Concurrent;

namespace Woojify.Core.Haptics;

/// <summary>The haptic engine. Accepts zone events from any connector,
/// synthesizes them into a stereo audio stream addressed to the vest,
/// and exposes live telemetry for the UI.</summary>
public sealed class HapticEngine
{
    public const int MaxVoices = 64;
    public const int Channels = 2;

    private readonly Voice[] _voices = Enumerable.Range(0, MaxVoices).Select(_ => new Voice()).ToArray();
    private readonly ConcurrentQueue<HapticEvent> _queue = new();
    private readonly object _profileLock = new();

    private CalibrationProfile _profile = CalibrationProfile.CreateDefault();
    private float _dcL, _dcR;
    private float _peakHoldL, _peakHoldR;
    private readonly float[] _zoneLevels = new float[6];
    private readonly int[] _zoneVoiceCount = new int[6];

    public int SampleRate { get; private set; } = 48000;
    public long EventsAccepted => Interlocked.Read(ref _eventsAcceptedField);
    private long _eventsDropped;
    public long EventsDropped { get { return Interlocked.Read(ref _eventsDropped); } }
    public long BlocksRendered { get; private set; }

    /// <summary>Raised whenever an event is accepted (used by the UI monitor).</summary>
    public event Action<HapticEvent>? EventObserved;

    public void SetProfile(CalibrationProfile profile)
    {
        lock (_profileLock) _profile = profile;
    }

    public CalibrationProfile SnapshotProfile() { lock (_profileLock) return _profile.Clone(); }

    public void SetSampleRate(int sampleRate)
    {
        if (sampleRate is >= 8000 and <= 192000) SampleRate = sampleRate;
    }

    /// <summary>Queue an event for rendering. Thread-safe; called from any connector.</summary>
    public void Submit(HapticEvent evt)
    {
        if (evt.Intensity <= 0f) return;
        _queue.Enqueue(evt);
        Interlocked.Increment(ref _eventsAcceptedField);
        EventObserved?.Invoke(evt);
    }

    private long _eventsAcceptedField;

    /// <summary>Shape a raw 0..1 intensity through the profile response curve.</summary>
    public float ShapeIntensity(float raw)
    {
        CalibrationProfile p;
        lock (_profileLock) p = _profile;
        float t = Math.Clamp(p.Global.IntensityThreshold, 0f, 0.5f);
        if (raw <= t) return 0f;
        float x = (raw - t) / (1f - t);
        float g = Math.Clamp(p.Global.IntensityGamma, 0.2f, 5f);
        return Math.Clamp(MathF.Pow(x, g), 0f, 1f);
    }

    /// <summary>Drain queued events into the voice pool. Called once per block
    /// before rendering so that event timing is quantized to the audio buffer,
    /// which keeps the render path allocation-free and predictable.</summary>
    private void PumpQueue()
    {
        CalibrationProfile p;
        lock (_profileLock) p = _profile;

        while (_queue.TryDequeue(out var evt))
        {
            float shaped = ShapeIntensity(evt.Intensity);
            if (shaped <= 0f) continue;

            if (!p.Zones.TryGetValue(evt.Zone, out var zp)) continue;
            var cat = p.Categories.TryGetValue(evt.Category, out var c)
                      ? c : p.Categories[EventCategory.Custom];
            if (cat == null) continue;

            if (evt.DurationMs > 0)
            {
                // Scale hold time with intensity feel (short taps stay short).
                float holdScale = 0.6f + 0.4f * shaped;
                var catScaled = cat.Clone();
                catScaled.HoldMs = MathF.Max(8f, catScaled.HoldMs * holdScale);
                StartVoice(evt.Zone, shaped, zp, catScaled);
            }
            else
            {
                StartVoice(evt.Zone, shaped, zp, cat);
            }
        }
    }

    private void StartVoice(Zone zone, float shaped, ZoneParams zp, CategoryParams cat)
    {
        Voice? best = null;
        // Prefer a free voice on the same zone, then any free voice,
        // else steal the quietest voice.
        for (int i = 0; i < _voices.Length; i++)
        {
            var v = _voices[i];
            if (!v.IsActive) { best = v; break; }
            best ??= v;
        }
        if (best == null) { Interlocked.Increment(ref _eventsDropped); return; }
        best.Start(zone, shaped, zp, cat, SampleRate);
    }

    /// <summary>Render one block of interleaved stereo float samples.
    /// The buffer is cleared, filled by voices, then passed through
    /// master gain, soft limiter and a DC blocker.</summary>
    public void Render(float[] buffer, int frames)
    {
        PumpQueue();

        Array.Clear(buffer, 0, frames * Channels);

        for (int i = 0; i < _voices.Length; i++)
        {
            var v = _voices[i];
            if (!v.IsActive) continue;
            v.Render(buffer, frames);
        }

        CalibrationProfile p;
        lock (_profileLock) p = _profile;

        float master = Math.Clamp(p.Global.MasterGain, 0f, 1f);
        float ceiling = Math.Clamp(p.Global.LimiterCeiling, 0.5f, 1f);
        float rcp = 1f / ceiling;

        Array.Clear(_zoneVoiceCount, 0, _zoneVoiceCount.Length);
        for (int i = 0; i < _voices.Length; i++)
        {
            var v = _voices[i];
            if (v.IsActive) _zoneVoiceCount[(int)v.Zone]++;
        }

        float maxAbsL = 0f, maxAbsR = 0f;
        for (int i = 0; i < frames; i++)
        {
            int l = i * 2, r = l + 1;

            float sl = SoftClip(buffer[l] * master * rcp) * ceiling;
            float sr = SoftClip(buffer[r] * master * rcp) * ceiling;

            // DC blocker (one-pole high-pass ~5 Hz).
            _dcL = 0.9995f * _dcL + 0.0005f * sl;
            _dcR = 0.9995f * _dcR + 0.0005f * sr;
            sl -= _dcL;
            sr -= _dcR;

            buffer[l] = sl;
            buffer[r] = sr;

            float al = MathF.Abs(sl), ar = MathF.Abs(sr);
            if (al > maxAbsL) maxAbsL = al;
            if (ar > maxAbsR) maxAbsR = ar;
        }

        _peakHoldL = MathF.Max(_peakHoldL * 0.98f, maxAbsL);
        _peakHoldR = MathF.Max(_peakHoldR * 0.98f, maxAbsR);

        // Zone live levels: combine envelope amplitude of active voices per zone.
        for (int z = 0; z < _zoneLevels.Length; z++) _zoneLevels[z] *= 0.90f;
        for (int i = 0; i < _voices.Length; i++)
        {
            var v = _voices[i];
            if (!v.IsActive) continue;
            int z = (int)v.Zone;
            float lvl = v.Peak * v.Envelope;
            if (lvl > _zoneLevels[z]) _zoneLevels[z] = lvl;
        }

        BlocksRendered++;
    }

    /// <summary>Fast, continuous soft-clip function (x/(1+|x|) shape, 0 input -> 0).</summary>
    private static float SoftClip(float x)
    {
        if (x >= 0f) return x / (1f + x);
        return x / (1f - x);
    }

    /// <summary>Live per-zone levels 0..1 (for the UI heatmap).</summary>
    public IReadOnlyList<float> ZoneLevels => _zoneLevels;

    /// <summary>Live output peak (post limiter) 0..1.</summary>
    public float OutputPeak => MathF.Max(_peakHoldL, _peakHoldR);

    /// <summary>Diagnostics snapshot.</summary>
    public EngineStats Stats => new()
    {
        EventsAccepted = EventsAccepted,
        EventsDropped = EventsDropped,
        BlocksRendered = BlocksRendered,
        ActiveVoices = _voices.Count(v => v.IsActive),
    };
}

public readonly struct EngineStats
{
    public long EventsAccepted { get; init; }
    public long EventsDropped { get; init; }
    public long BlocksRendered { get; init; }
    public int ActiveVoices { get; init; }
}
