namespace Woojify.Core.Haptics;

/// <summary>Envelope states for a single haptic voice.</summary>
internal enum VoiceState { Idle, Attack, Hold, Release }

/// <summary>One active haptic voice: a sine oscillator at the zone's carrier
/// frequency, shaped by an attack/hold/release envelope and optional
/// amplitude modulation ("texture"). Fully allocation-free while running.</summary>
internal sealed class Voice
{
    private const int TableSize = 4096;
    private static readonly float[] SinTable = BuildTable();

    private static float[] BuildTable()
    {
        var t = new float[TableSize + 1];
        for (int i = 0; i <= TableSize; i++)
            t[i] = MathF.Sin(2f * MathF.PI * i / TableSize);
        return t;
    }

    public VoiceState State { get; private set; } = VoiceState.Idle;
    public Zone Zone { get; private set; }
    public float Peak { get; private set; }
    public float Envelope { get; private set; }

    private float _phase;
    private float _phaseInc;
    private float _amPhase;
    private float _amPhaseInc;
    private float _amDepth;
    private int _attackSamples, _holdSamples, _releaseSamples;
    private int _samplesInState;
    private float _panL, _panR;
    private float _gain;

    public bool IsActive => State != VoiceState.Idle;

    public void Start(Zone zone, float shapedIntensity, ZoneParams zoneParams,
                      CategoryParams cat, int sampleRate)
    {
        Zone = zone;
        Peak = shapedIntensity * zoneParams.Gain * cat.Gain;
        if (Peak <= 0f) { State = VoiceState.Idle; return; }

        _gain = zoneParams.Gain;
        _phase = 0f;
        _phaseInc = zoneParams.CarrierHz / sampleRate;
        if (_phaseInc is < 0f or > 0.45f) _phaseInc = 0.05f; // 20..~21k sanity clamp

        _amPhase = 0f;
        _amPhaseInc = cat.AmHz > 0.01f ? cat.AmHz / sampleRate : 0f;
        _amDepth = Math.Clamp(cat.AmDepth, 0f, 0.9f);

        _attackSamples = Math.Max(1, (int)(cat.AttackMs * sampleRate / 1000f));
        _holdSamples = Math.Max(0, (int)(cat.HoldMs * sampleRate / 1000f));
        _releaseSamples = Math.Max(1, (int)(cat.ReleaseMs * sampleRate / 1000f));
        _samplesInState = 0;
        Envelope = 0f;

        _panL = Math.Clamp(zoneParams.PanLeft, 0f, 1f);
        _panR = Math.Clamp(zoneParams.PanRight, 0f, 1f);

        State = VoiceState.Attack;
    }

    /// <summary>Render this voice into the interleaved stereo mix.
    /// Adds amplitude * pan weights to the L/R slots for each frame.</summary>
    public void Render(float[] buffer, int frames)
    {
        if (State == VoiceState.Idle) return;

        for (int i = 0; i < frames; i++)
        {
            AdvanceEnvelope();
            if (State == VoiceState.Idle) break;

            float amp = Peak * Envelope;
            if (_amDepth > 0f && _amPhaseInc > 0f)
            {
                amp *= 1f - _amDepth + _amDepth * TableLookup(_amPhase);
                _amPhase += _amPhaseInc;
                if (_amPhase >= 1f) _amPhase -= 1f;
            }

            float s = TableLookup(_phase);
            _phase += _phaseInc;
            if (_phase >= 1f) _phase -= 1f;

            int l = i * 2, r = l + 1;
            buffer[l] += s * amp * _panL;
            buffer[r] += s * amp * _panR;
        }
    }

    private void AdvanceEnvelope()
    {
        switch (State)
        {
            case VoiceState.Attack:
                _samplesInState++;
                Envelope = _attackSamples <= 1 ? 1f : (float)_samplesInState / _attackSamples;
                if (_samplesInState >= _attackSamples)
                {
                    Envelope = 1f;
                    _samplesInState = 0;
                    State = _holdSamples > 0 ? VoiceState.Hold : VoiceState.Release;
                }
                break;
            case VoiceState.Hold:
                _samplesInState++;
                Envelope = 1f;
                if (_samplesInState >= _holdSamples)
                {
                    _samplesInState = 0;
                    State = VoiceState.Release;
                }
                break;
            case VoiceState.Release:
                _samplesInState++;
                Envelope = 1f - (float)_samplesInState / _releaseSamples;
                if (Envelope <= 0f || _samplesInState >= _releaseSamples)
                {
                    Envelope = 0f;
                    State = VoiceState.Idle;
                }
                break;
        }
    }

    private static float TableLookup(float phase)
    {
        float pos = phase * TableSize;
        int i0 = (int)pos;
        float frac = pos - i0;
        int i1 = i0 + 1;
        return SinTable[i0] + (SinTable[i1] - SinTable[i0]) * frac;
    }
}
