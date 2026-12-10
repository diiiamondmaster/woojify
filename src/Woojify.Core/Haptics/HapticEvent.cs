namespace Woojify.Core.Haptics;

/// <summary>A normalized haptic event, already mapped to a vest zone.
/// Every ingestion connector (bHaptics protocol, OSC, audio analysis,
/// built-in tests) funnels down to this single type.</summary>
public readonly struct HapticEvent
{
    public Zone Zone { get; init; }
    /// <summary>0..1 requested intensity (before the response curve).</summary>
    public float Intensity { get; init; }
    /// <summary>Requested duration in milliseconds (categories may override).</summary>
    public int DurationMs { get; init; }
    public EventCategory Category { get; init; }

    public HapticEvent(Zone zone, float intensity, int durationMs, EventCategory category)
    {
        Zone = zone;
        Intensity = Math.Clamp(intensity, 0f, 1f);
        DurationMs = Math.Max(0, durationMs);
        Category = category;
    }
}
