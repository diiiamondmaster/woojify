using Woojify.Core.Haptics;

namespace Woojify.Core.Audio;

/// <summary>Generates the audition pack: WAV recordings of exactly what the
/// vest would receive for each effect. Users can play these straight to the
/// vest (BT or 3.5mm) to audition the effect set, or use them to sanity
/// check the synthesis on any machine.</summary>
public static class AuditionPack
{
    private sealed record TimelineItem(int AtMs, HapticEvent Event);
    private sealed record DemoItem(string FileName, string Title, List<TimelineItem> Timeline);

    private static readonly string[] ZoneNames =
        { "Chest L", "Chest R", "Side L", "Side R", "Back L", "Back R" };

    /// <summary>Write the pack into a folder; returns the file list.</summary>
    public static List<string> GenerateTo(string outDir, Action<string>? progress = null)
    {
        Directory.CreateDirectory(outDir);
        var files = new List<string>();
        var items = BuildItems();
        foreach (var item in items)
        {
            var path = Path.Combine(outDir, item.FileName);
            RenderTimeline(path, item.Timeline);
            files.Add(path);
            progress?.Invoke(item.FileName);
        }
        var probes = Path.Combine(outDir, "09_calibration_probes.wav");
        WriteCalibrationWav(probes);
        files.Add(probes);
        return files;
    }

    public static string Describe()
    {
        var items = BuildItems();
        return string.Join("\n", items.Select(i => $"{i.FileName}: {i.Title}")) +
               "\n09_calibration_probes.wav: left/right tones at 45/60/85 Hz";
    }

    private static List<DemoItem> BuildItems() => new()
    {
        new("01_zone_tour.wav", "Each zone in sequence: chest L/R, side L/R, back L/R",
            Enumerable.Range(0, 6)
                .Select(i => new TimelineItem(i * 450, new HapticEvent((Zone)i, 1f, 250, EventCategory.Melee)))
                .ToList()),
        new("02_gunfire_bursts.wav", "Gunfire bursts alternating chest L / chest R",
            Enumerable.Range(0, 10)
                .Select(i => new TimelineItem(i * 220,
                    new HapticEvent(i % 2 == 0 ? Zone.FrontLeft : Zone.FrontRight, 0.85f, 60, EventCategory.Gunfire)))
                .ToList()),
        new("03_impact_back_right.wav", "Heavy impact - back right",
            new List<TimelineItem> { new(200, new HapticEvent(Zone.BackRight, 1f, 220, EventCategory.Impact)) }),
        new("04_heartbeats.wav", "Low-health heartbeat",
            Enumerable.Range(0, 6)
                .Select(i => new TimelineItem(i * 800, new HapticEvent(Zone.BackLeft, 0.7f, 130, EventCategory.Heartbeat)))
                .ToList()),
        new("05_magic_bloom.wav", "Spell cast bloom (front, rising)",
            new List<TimelineItem> { new(200, new HapticEvent(Zone.FrontRight, 0.85f, 300, EventCategory.Magic)) }),
        new("06_ambience_rumble.wav", "Sustained engine / wind ambience",
            new List<TimelineItem>
            {
                new(100, new HapticEvent(Zone.BackLeft, 0.5f, 600, EventCategory.Ambience)),
                new(100, new HapticEvent(Zone.BackRight, 0.5f, 600, EventCategory.Ambience)),
                new(1500, new HapticEvent(Zone.BackLeft, 0.35f, 600, EventCategory.Ambience)),
                new(1500, new HapticEvent(Zone.BackRight, 0.35f, 600, EventCategory.Ambience)),
            }),
        new("07_surround_sweep.wav", "Directional sweep around the torso",
            new List<TimelineItem>
            {
                new(150, new HapticEvent(Zone.FrontLeft, 0.9f, 160, EventCategory.Melee)),
                new(350, new HapticEvent(Zone.SideLeft, 0.9f, 160, EventCategory.Melee)),
                new(550, new HapticEvent(Zone.BackLeft, 0.9f, 160, EventCategory.Melee)),
                new(750, new HapticEvent(Zone.BackRight, 0.9f, 160, EventCategory.Melee)),
                new(950, new HapticEvent(Zone.SideRight, 0.9f, 160, EventCategory.Melee)),
                new(1150, new HapticEvent(Zone.FrontRight, 0.9f, 160, EventCategory.Melee)),
            }),
        new("08_full_firefight.wav", "Mixed firefight: gunfire both sides + impacts + heartbeat",
            BuildFirefight()),
    };

    private static List<TimelineItem> BuildFirefight()
    {
        var t = new List<TimelineItem>();
        var rng = new Random(7);
        for (int i = 0; i < 14; i++)
            t.Add(new TimelineItem(120 + i * 160,
                new HapticEvent(rng.Next(2) == 0 ? Zone.FrontLeft : Zone.FrontRight,
                    0.6f + 0.3f * (float)rng.NextDouble(), 50, EventCategory.Gunfire)));
        t.Add(new TimelineItem(700, new HapticEvent(Zone.BackLeft, 1f, 200, EventCategory.Impact)));
        t.Add(new TimelineItem(1500, new HapticEvent(Zone.BackRight, 1f, 200, EventCategory.Impact)));
        t.Add(new TimelineItem(2200, new HapticEvent(Zone.BackLeft, 0.7f, 130, EventCategory.Heartbeat)));
        t.Add(new TimelineItem(2900, new HapticEvent(Zone.BackLeft, 0.7f, 130, EventCategory.Heartbeat)));
        return t;
    }

    private static void RenderTimeline(string path, List<TimelineItem> timeline)
    {
        const int rate = 48000;
        var engine = new HapticEngine();
        engine.SetSampleRate(rate);
        using var wav = new WavSink(path, rate);
        var buf = new float[480 * 2];
        int totalMs = timeline.Count == 0 ? 1000 : timeline.Max(t => t.AtMs) + 1400;

        for (int b = 0; b < totalMs / 10; b++)
        {
            int nowMs = b * 10;
            foreach (var t in timeline.Where(t => t.AtMs > nowMs - 10 && t.AtMs <= nowMs))
                engine.Submit(t.Event);
            engine.Render(buf, 480);
            wav.Write(buf, 480);
        }
    }

    private static void WriteCalibrationWav(string path)
    {
        const int rate = 48000;
        using var wav = new WavSink(path, rate);
        var buf = new float[480 * 2];
        foreach (var f in new[] { 45f, 60f, 85f })
        {
            for (int ch = 0; ch < 2; ch++)
            {
                int blocks = 40; // 400 ms per probe
                int b = 0;
                float phase = 0;
                while (b < blocks)
                {
                    Array.Clear(buf, 0, buf.Length);
                    for (int i = 0; i < 480; i++)
                    {
                        float s = MathF.Sin(2 * MathF.PI * f * phase / rate);
                        if (b < 4) s *= b / 4f;
                        if (b >= blocks - 8) s *= (blocks - b) / 8f;
                        buf[i * 2 + ch] = s * 0.85f;
                        phase++;
                    }
                    wav.Write(buf, 480);
                    b++;
                }
                for (int s2 = 0; s2 < 20; s2++)
                {
                    Array.Clear(buf, 0, buf.Length);
                    wav.Write(buf, 480);
                }
            }
        }
    }
}
