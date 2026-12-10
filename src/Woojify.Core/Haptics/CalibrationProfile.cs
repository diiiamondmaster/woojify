using System.Text.Json;

namespace Woojify.Core.Haptics;

/// <summary>The six physical haptic zones of the Woojer Vest Edge.</summary>
public enum Zone
{
    FrontLeft = 0,
    FrontRight = 1,
    SideLeft = 2,
    SideRight = 3,
    BackLeft = 4,
    BackRight = 5,
}

/// <summary>Categories let one tuning profile shape different game feels.</summary>
public enum EventCategory
{
    Impact,    // getting hit / explosions / melee
    Gunfire,   // player or nearby gunfire
    Melee,     // landing hits, blocking
    Magic,     // spells, telegraphs
    Footstep,  // footsteps, small thuds
    Heartbeat, // low health heartbeat
    Ambience,  // engine rumble, wind, sustained bass
    UI,        // menus, clicks
    Custom,    // raw protocol data with no known category
}

/// <summary>Per-zone tunable parameters. Defaults encode our best-guess
/// transfer model of the vest DSP (stereo pan + carrier frequency band);
/// the calibration wizard refines these per user.</summary>
public sealed class ZoneParams
{
    public float Gain { get; set; } = 1.0f;      // 0..2
    public float CarrierHz { get; set; } = 60f;  // 20..200 (vest haptic band)
    public float PanLeft { get; set; } = 0.5f;   // 0..1 share of left channel
    public float PanRight { get; set; } = 0.5f;   // 0..1 share of right channel

    public ZoneParams Clone() => (ZoneParams)MemberwiseClone();
}

/// <summary>Envelope + texture character for a category of events.</summary>
public sealed class CategoryParams
{
    public float Gain { get; set; } = 1.0f;        // 0..2 multiplier
    public float AttackMs { get; set; } = 4f;      // ramp up
    public float HoldMs { get; set; } = 60f;       // sustain at peak
    public float ReleaseMs { get; set; } = 140f;   // ramp down
    public float AmHz { get; set; } = 0f;          // amplitude modulation ("texture")
    public float AmDepth { get; set; } = 0f;       // 0..0.9

    public CategoryParams Clone() => (CategoryParams)MemberwiseClone();
}

/// <summary>Global shaping parameters.</summary>
public sealed class GlobalParams
{
    public float MasterGain { get; set; } = 0.9f;       // 0..1
    public float LimiterCeiling { get; set; } = 0.97f;  // soft-clip ceiling
    public float IntensityGamma { get; set; } = 1.0f;   // response curve exponent
    public float IntensityThreshold { get; set; } = 0.0f; // dead zone 0..0.5

    public GlobalParams Clone() => (GlobalParams)MemberwiseClone();
}

/// <summary>A named, versioned tuning profile (global + zones + categories).</summary>
public sealed class CalibrationProfile
{
    public const int SchemaVersion = 1;

    public int Version { get; set; } = SchemaVersion;
    public string Name { get; set; } = "Default";
    public string Game { get; set; } = "Global";
    public GlobalParams Global { get; set; } = new();
    public Dictionary<Zone, ZoneParams> Zones { get; set; } = new();
    public Dictionary<EventCategory, CategoryParams> Categories { get; set; } = new();

    public static CalibrationProfile CreateDefault(string name = "Default", string game = "Global")
    {
        var p = new CalibrationProfile { Name = name, Game = game };
        p.Zones[Zone.FrontLeft] = new ZoneParams { CarrierHz = 85f, PanLeft = 0.92f, PanRight = 0.08f };
        p.Zones[Zone.FrontRight] = new ZoneParams { CarrierHz = 85f, PanLeft = 0.08f, PanRight = 0.92f };
        p.Zones[Zone.SideLeft] = new ZoneParams { CarrierHz = 60f, PanLeft = 0.70f, PanRight = 0.30f };
        p.Zones[Zone.SideRight] = new ZoneParams { CarrierHz = 60f, PanLeft = 0.30f, PanRight = 0.70f };
        p.Zones[Zone.BackLeft] = new ZoneParams { CarrierHz = 45f, PanLeft = 0.86f, PanRight = 0.14f };
        p.Zones[Zone.BackRight] = new ZoneParams { CarrierHz = 45f, PanLeft = 0.14f, PanRight = 0.86f };

        p.Categories[EventCategory.Gunfire] = new CategoryParams { AttackMs = 2, HoldMs = 40, ReleaseMs = 90, AmHz = 22, AmDepth = 0.5f };
        p.Categories[EventCategory.Impact] = new CategoryParams { AttackMs = 4, HoldMs = 70, ReleaseMs = 140, AmHz = 10, AmDepth = 0.25f };
        p.Categories[EventCategory.Melee] = new CategoryParams { AttackMs = 4, HoldMs = 80, ReleaseMs = 160, AmHz = 8, AmDepth = 0.2f };
        p.Categories[EventCategory.Magic] = new CategoryParams { AttackMs = 60, HoldMs = 80, ReleaseMs = 260, AmHz = 6, AmDepth = 0.3f };
        p.Categories[EventCategory.Footstep] = new CategoryParams { AttackMs = 5, HoldMs = 20, ReleaseMs = 60 };
        p.Categories[EventCategory.Heartbeat] = new CategoryParams { AttackMs = 20, HoldMs = 60, ReleaseMs = 200 };
        p.Categories[EventCategory.Ambience] = new CategoryParams { AttackMs = 150, HoldMs = 400, ReleaseMs = 300 };
        p.Categories[EventCategory.UI] = new CategoryParams { AttackMs = 2, HoldMs = 30, ReleaseMs = 60 };
        p.Categories[EventCategory.Custom] = new CategoryParams { AttackMs = 4, HoldMs = 60, ReleaseMs = 120 };
        return p;
    }

    public CalibrationProfile Clone()
    {
        var p = new CalibrationProfile
        {
            Version = Version,
            Name = Name,
            Game = Game,
            Global = Global.Clone(),
        };
        foreach (var (k, v) in Zones) p.Zones[k] = v.Clone();
        foreach (var (k, v) in Categories) p.Categories[k] = v.Clone();
        return p;
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOpts);

    public static CalibrationProfile? FromJson(string json)
    {
        try
        {
            var p = JsonSerializer.Deserialize<CalibrationProfile>(json, JsonOpts);
            if (p == null) return null;
            // Repair partially-valid profiles instead of failing.
            if (p.Zones.Count < 6)
            {
                var def = CreateDefault();
                foreach (var z in Enum.GetValues<Zone>())
                    if (!p.Zones.ContainsKey(z)) p.Zones[z] = def.Zones[z];
            }
            if (p.Categories.Count == 0)
            {
                var def = CreateDefault();
                foreach (var c in Enum.GetValues<EventCategory>())
                    if (!p.Categories.ContainsKey(c)) p.Categories[c] = def.Categories[c];
            }
            return p;
        }
        catch { return null; }
    }

    internal static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
}

/// <summary>Simple JSON profile store (file per profile) under a folder.</summary>
public sealed class ProfileStore
{
    private readonly string _folder;
    public ProfileStore(string folder) => _folder = folder;
    public string Folder => _folder;

    public void Save(CalibrationProfile profile)
    {
        Directory.CreateDirectory(_folder);
        var safe = string.Concat(profile.Name.Split(Path.GetInvalidFileNameChars()));
        File.WriteAllText(Path.Combine(_folder, safe + ".json"), profile.ToJson());
    }

    public List<CalibrationProfile> LoadAll()
    {
        var list = new List<CalibrationProfile>();
        if (!Directory.Exists(_folder)) return list;
        foreach (var f in Directory.GetFiles(_folder, "*.json"))
        {
            var p = CalibrationProfile.FromJson(File.ReadAllText(f));
            if (p != null) list.Add(p);
        }
        return list;
    }
}
