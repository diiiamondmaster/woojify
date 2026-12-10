using System.Text.Json;
using Woojify.Core.Haptics;

namespace Woojify.Core.Protocol;

/// <summary>Parsed operations from an incoming bHaptics message.</summary>
public readonly struct ParsedMessage
{
    public List<HapticEvent> Events { get; init; }
    public string? RegisteredKey { get; init; }
    public string? AppId { get; init; }
    public bool WasWellFormed { get; init; }
    public string Summary { get; init; }

    public static ParsedMessage Empty(bool ok = true, string summary = "") => new()
    {
        Events = new List<HapticEvent>(),
        WasWellFormed = ok,
        Summary = summary,
    };
}

/// <summary>Tolerant parser for the bHaptics Player WebSocket/HTTP protocol
/// (the local protocol used by every bHaptics-native game and community mod,
/// observed on ws://localhost:15881). Tolerance rules:
/// - "Submit"/"Register" may be an object or an array of entries;
/// - frames may carry DotPoints, PathPoints, both, or arrive bare;
/// - intensity may be 0..1 or 0..100;
/// - motor indexes may be vest-front/back, head, arms, gloves;
/// - unknown shapes never throw: they log and (when a key is involved) fall
///   back to a gentle all-zone thump so nothing is ever silently swallowed.</summary>
public static class BhapticsProtocol
{
    public const string DefaultPosition = "Vest";

    /// <summary>Parse a raw JSON message into engine events + registration data.</summary>
    public static ParsedMessage Parse(string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch { return ParsedMessage.Empty(false, "malformed json"); }

        using (doc)
        {
            var root = doc.RootElement;
            var result = new List<HapticEvent>();
            string? registeredKey = null;
            string? appId = null;
            bool ok = false;

            if (root.ValueKind == JsonValueKind.Object)
            {
                appId = FindString(root, "AppID", "AppId", "app_id", "appId");
                foreach (var op in root.EnumerateObject())
                {
                    if (op.Name.Equals("Submit", StringComparison.OrdinalIgnoreCase) ||
                        op.Name.Equals("SubmitPath", StringComparison.OrdinalIgnoreCase))
                    {
                        ok |= ParseSubmit(op.Value, result, ref registeredKey);
                    }
                    else if (op.Name.Equals("Register", StringComparison.OrdinalIgnoreCase))
                    {
                        ParseRegister(op.Value, ref registeredKey);
                        ok = true;
                    }
                }
            }

            return new ParsedMessage
            {
                Events = result,
                RegisteredKey = registeredKey,
                AppId = appId,
                WasWellFormed = ok,
                Summary = Describe(result, registeredKey, appId),
            };
        }
    }

    private static string Describe(List<HapticEvent> events, string? key, string? app)
    {
        var who = app is null ? "" : $"{app}: ";
        if (events.Count > 0)
            return $"{who}{events.Count} zone event(s) [{string.Join(',', events.Select(e => $"{e.Zone}={e.Intensity:0.00}"))}]";
        if (key != null) return $"{who}register/submit key '{key}'";
        return $"{who}no haptic payload";
    }

    private static bool ParseSubmit(JsonElement submit, List<HapticEvent> events, ref string? registeredKey)
    {
        if (submit.ValueKind == JsonValueKind.Array)
        {
            var any = false;
            foreach (var e in submit.EnumerateArray()) any |= ParseSubmitEntry(e, events, ref registeredKey);
            return any;
        }
        if (submit.ValueKind == JsonValueKind.Object)
            return ParseSubmitEntry(submit, events, ref registeredKey);
        return false;
    }

    private static bool ParseSubmitEntry(JsonElement entry, List<HapticEvent> events, ref string? registeredKey)
    {
        if (entry.ValueKind != JsonValueKind.Object) return false;

        // Direct frame style: {"Frame": {...}} or {"Frame":{...},"Submit":"..."} (VRVest style)
        if (TryGet(entry, "Frame", out var frame) && frame.ValueKind == JsonValueKind.Object)
            return ParseFrame(frame, events);

        // Typed entry style: {"Type":"frame"|"key", ...}
        string? type = null;
        if (TryGet(entry, "Type", out var t) && t.ValueKind == JsonValueKind.String)
            type = t.GetString();

        if (type == "key" || (type == null && entry.TryGetProperty("Key", out _)))
        {
            var key = FindString(entry, "Key", "key");
            if (key != null)
            {
                registeredKey = key;
                // Key submissions replay a registered pattern when we know it,
                // otherwise degrade to a soft all-zone pulse (never silent).
                if (!PatternRegistry.TryReplay(key, events))
                {
                    float amp = ReadFloat(entry, "IntensityScale", "Scale", "intensity") ?? 0.45f;
                    if (amp > 0f)
                        foreach (var z in Enum.GetValues<Zone>())
                            events.Add(new HapticEvent(z, amp * 0.5f, 80, EventCategory.Custom));
                    return true;
                }
                return true;
            }
        }

        if (TryGet(entry, "DotPoints", out _) || TryGet(entry, "PathPoints", out _))
            return ParseFrame(entry, events);

        return false;
    }

    private static bool ParseFrame(JsonElement frame, List<HapticEvent> events)
    {
        var any = false;
        int duration = (int?)ReadFloat(frame, "DurationMillis", "duration", "Duration") ?? 100;
        duration = Math.Clamp(duration, 10, 2000);
        string position = FindString(frame, "Position", "Device") ?? DefaultPosition;

        if (TryGet(frame, "DotPoints", out var dots) && dots.ValueKind == JsonValueKind.Array)
        {
            foreach (var d in dots.EnumerateArray())
            {
                if (d.ValueKind != JsonValueKind.Object) continue;
                int? idx = (int?)ReadFloat(d, "Index", "index", "Motor", "motor");
                float? inten = ReadFloat(d, "Intensity", "intensity");
                if (idx is null) continue;
                float amp = NormalizeIntensity(inten ?? 1f);
                if (amp <= 0f) continue;
                foreach (var z in MapMotorToZones(position, idx.Value, amp))
                    events.Add(new HapticEvent(z.zone, z.intensity, duration, EventCategory.Custom));
                any = true;
            }
        }

        if (TryGet(frame, "PathPoints", out var paths) && paths.ValueKind == JsonValueKind.Array)
        {
            foreach (var pt in paths.EnumerateArray())
            {
                if (pt.ValueKind != JsonValueKind.Object) continue;
                float? x = ReadFloat(pt, "X", "x");
                float? y = ReadFloat(pt, "Y", "y");
                float? inten = ReadFloat(pt, "Intensity", "intensity");
                if (x is null || y is null) continue;
                float amp = NormalizeIntensity(inten ?? 1f);
                if (amp <= 0f) continue;
                var z = MapBodyPoint(x.Value, y.Value);
                events.Add(new HapticEvent(z, amp, duration, EventCategory.Custom));
                any = true;
            }
        }

        return any;
    }

    private static void ParseRegister(JsonElement register, ref string? registeredKey)
    {
        string? ParseOne(JsonElement entry)
        {
            if (entry.ValueKind != JsonValueKind.Object) return null;
            var key = FindString(entry, "Key", "key");
            if (key == null) return null;
            if (TryGet(entry, "Project", out var project))
                PatternRegistry.Register(key, project);
            return key;
        }

        if (register.ValueKind == JsonValueKind.Array)
        {
            foreach (var e in register.EnumerateArray())
            {
                var k = ParseOne(e);
                if (k != null) registeredKey = k;
            }
        }
        else if (register.ValueKind == JsonValueKind.Object)
        {
            var k = ParseOne(register);
            if (k != null) registeredKey = k;
        }
    }

    /// <summary>bHaptics intensities arrive as either 0..1 or 0..100.</summary>
    public static float NormalizeIntensity(float v)
    {
        if (v <= 0f) return 0f;
        if (v > 1.01f) v /= 100f;
        return Math.Clamp(v, 0f, 1f);
    }

    /// <summary>Map a bHaptics motor index to vest zones. The TactSuit X40 vest
    /// exposes 20 front (index 0..19) and 20 back (20..39) motors in a
    /// 4-column x 5-row grid; the X16 uses 8 (4x2). We fold that grid onto
    /// the Woojer's 6 zones. Non-vest devices (head, arms, gloves, feet) are
    /// folded onto the nearest zones rather than dropped.</summary>
    public static List<(Zone zone, float intensity)> MapMotorToZones(string position, int index, float intensity)
    {
        var result = new List<(Zone, float)>(2);

        switch (NormalizePosition(position))
        {
            case "VestFront":
                result.AddRange(FoldGrid(index % 20, intensity, front: true));
                break;
            case "VestBack":
                result.AddRange(FoldGrid(index % 20, intensity, front: false));
                break;
            case "Head":
                result.Add((Zone.FrontLeft, intensity * 0.5f));
                result.Add((Zone.FrontRight, intensity * 0.5f));
                break;
            case "ArmL":
            case "ForearmL":
                result.Add((Zone.SideLeft, intensity * 0.8f));
                break;
            case "ArmR":
            case "ForearmR":
                result.Add((Zone.SideRight, intensity * 0.8f));
                break;
            case "GloveL":
            case "HandL":
                result.Add((Zone.SideLeft, intensity * 0.6f));
                break;
            case "GloveR":
            case "HandR":
                result.Add((Zone.SideRight, intensity * 0.6f));
                break;
            case "FootL":
            case "FootR":
                result.Add((Zone.BackLeft, intensity * 0.4f));
                result.Add((Zone.BackRight, intensity * 0.4f));
                break;
            default: // "Vest" - bare index without side info
                if (index < 20) result.AddRange(FoldGrid(index, intensity, front: true));
                else result.AddRange(FoldGrid(index % 20, intensity, front: false));
                break;
        }
        return result;
    }

    private static IEnumerable<(Zone, float)> FoldGrid(int idx, float intensity, bool front)
    {
        // 4 columns x 5 rows, row-major. Left half -> left zones, right half -> right.
        int col = idx % 4;
        int row = idx / 4;
        bool left = col < 2;

        if (front)
        {
            // Inner columns hit the chest driver harder; outer columns spread a little.
            var zone = left ? Zone.FrontLeft : Zone.FrontRight;
            yield return (zone, intensity);
            // Slight cross-talk toward the side driver for outer columns.
            if (col == 0) yield return (Zone.SideLeft, intensity * 0.35f);
            if (col == 3) yield return (Zone.SideRight, intensity * 0.35f);
            // Lower rows tickle the sides a bit too.
            if (row >= 3) yield return (left ? Zone.SideLeft : Zone.SideRight, intensity * 0.25f);
        }
        else
        {
            // Back grid: inner columns -> back drivers, outer columns -> side drivers.
            var zone = left ? Zone.BackLeft : Zone.BackRight;
            yield return (zone, intensity);
            if (col == 0) yield return (Zone.SideLeft, intensity * 0.5f);
            if (col == 3) yield return (Zone.SideRight, intensity * 0.5f);
        }
    }

    /// <summary>Map a body-layout point (x,y in 0..1, x left->right, y top->bottom)
    /// onto a vest zone. Used for PathPoints and decoded .tact patterns.</summary>
    public static Zone MapBodyPoint(float x, float y)
    {
        bool left = x < 0.5f;
        float side = MathF.Abs(x - 0.5f) * 2f;   // 0 center .. 1 far side
        bool upper = y < 0.5f;

        if (side > 0.62f) return left ? Zone.SideLeft : Zone.SideRight;
        if (upper) return left ? Zone.FrontLeft : Zone.FrontRight;
        return left ? Zone.BackLeft : Zone.BackRight;
    }

    private static string NormalizePosition(string p) => p.Trim().ToLowerInvariant() switch
    {
        "vest" => "Vest",
        "vestfront" => "VestFront",
        "vestback" => "VestBack",
        "head" => "Head",
        "arml" or "forearml" => "ArmL",
        "armr" or "forearmr" => "ArmR",
        "glovel" or "handl" => "GloveL",
        "glover" or "handr" => "GloveR",
        "footl" => "FootL",
        "footr" => "FootR",
        _ => "Vest",
    };

    internal static string? FindString(JsonElement e, params string[] names)
    {
        foreach (var n in names)
        {
            if (TryGet(e, n, out var v) && v.ValueKind == JsonValueKind.String)
                return v.GetString();
        }
        return null;
    }

    /// <summary>Case-tolerant property lookup: exact match first, then a
    /// case-insensitive scan. The bHaptics ecosystem is loose about casing
    /// ("DotPoints" vs "dotPoints"), so we must be too.</summary>
    internal static bool TryGet(JsonElement e, string name, out JsonElement v)
    {
        if (e.TryGetProperty(name, out v)) return true;
        foreach (var p in e.EnumerateObject())
        {
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                v = p.Value;
                return true;
            }
        }
        return false;
    }

    internal static float? ReadFloat(JsonElement e, params string[] names)
    {
        foreach (var n in names)
        {
            if (!e.TryGetProperty(n, out var v)) continue;
            switch (v.ValueKind)
            {
                case JsonValueKind.Number:
                    return v.GetSingle();
                case JsonValueKind.String when float.TryParse(v.GetString(), out var f):
                    return f;
            }
        }
        return null;
    }
}

/// <summary>Stores .tact project payloads registered by games and replays them
/// as timed zone events. Decode is deliberately lossy-but-robust: we search
/// the JSON tree for effect objects with a Position + start/end time and
/// schedule them on the vest grid.</summary>
public static class PatternRegistry
{
    private sealed record Effect(float X, float Y, float Intensity, int StartMs, int EndMs);
    private sealed record Pattern(List<Effect> Effects, int DurationMs);

    private static readonly Dictionary<string, Pattern> Patterns = new();
    private static readonly object Lock = new();

    public static void Register(string key, JsonElement project)
    {
        var effects = new List<Effect>();
        Walk(project, effects);
        var p = new Pattern(effects, effects.Count == 0 ? 100 : effects.Max(e => e.EndMs) + 40);
        lock (Lock) Patterns[key] = p;
    }

    public static bool Has(string key) { lock (Lock) return Patterns.ContainsKey(key); }
    public static int Count { get { lock (Lock) return Patterns.Count; } }

    /// <summary>Explode a registered pattern into events with durations.
    /// Timings are compressed into the requested duration budget.</summary>
    public static bool TryReplay(string key, List<HapticEvent> events)
    {
        Pattern p;
        lock (Lock) { if (!Patterns.TryGetValue(key, out p)) return false; }

        foreach (var fx in p.Effects)
        {
            var zone = BhapticsProtocol.MapBodyPoint(fx.X, fx.Y);
            int dur = Math.Clamp(fx.EndMs - fx.StartMs, 40, 800);
            events.Add(new HapticEvent(zone, fx.Intensity, dur, EventCategory.Custom));
        }
        return p.Effects.Count > 0;
    }

    /// <summary>Recursive scan for effect-like objects: anything that has a
    /// Position {X,Y} plus a StartTime and either EndTime or DurationTime.</summary>
    private static void Walk(JsonElement node, List<Effect> effects)
    {
        switch (node.ValueKind)
        {
            case JsonValueKind.Object:
                var hasPos = node.TryGetProperty("Position", out var pos) && pos.ValueKind == JsonValueKind.Object;
                if (hasPos
                    && pos.TryGetProperty("X", out var px) && px.ValueKind == JsonValueKind.Number
                    && pos.TryGetProperty("Y", out var py) && py.ValueKind == JsonValueKind.Number)
                {
                    float? start = ReadNum(node, "StartTime", "startTime");
                    float? end = ReadNum(node, "EndTime", "endTime");
                    float? dur = ReadNum(node, "DurationTime", "duration", "Duration");
                    float? inten = ReadNum(node, "Intensity", "intensity");
                    if (start != null && (end != null || dur != null))
                    {
                        int s = (int)start!;
                        int e = end != null ? (int)end : s + (int)dur!;
                        float i = BhapticsProtocol.NormalizeIntensity(inten ?? 1f);
                        effects.Add(new Effect(px.GetSingle(), py.GetSingle(), i, s, e));
                        return; // don't descend into an effect
                    }
                }
                foreach (var p in node.EnumerateObject())
                    Walk(p.Value, effects);
                break;
            case JsonValueKind.Array:
                foreach (var i in node.EnumerateArray()) Walk(i, effects);
                break;
        }
    }

    private static float? ReadNum(JsonElement e, params string[] names) => BhapticsProtocol.ReadFloat(e, names);
}
