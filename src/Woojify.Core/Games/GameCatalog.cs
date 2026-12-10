namespace Woojify.Core.Games;

public enum SupportKind
{
    /// <summary>Game ships with bHaptics integration: connects to our
    /// player stand-in automatically. Nothing to install.</summary>
    NativeBhaptics,
    /// <summary>A community MelonLoader/BepInEx/VScript mod adds bHaptics
    /// output. Install the mod once, then it talks to us.</summary>
    CommunityMod,
    /// <summary>No event source available yet: covered by the audio-analysis
    /// fallback (WASAPI loopback DSP).</summary>
    AudioFallback,
}

public sealed class ModInfo
{
    public string Name { get; init; } = "";
    public string Framework { get; init; } = "";   // MelonLoader, BepInEx, VScript, NMSpy...
    public string Url { get; init; } = "";          // where to get it
    public string Install { get; init; } = "";      // where the mod files go
    public string Notes { get; init; } = "";
}

public sealed class CatalogGame
{
    public string Title { get; init; } = "";
    public int[] SteamAppIds { get; init; } = Array.Empty<int>();
    public string[] NameMatchers { get; init; } = Array.Empty<string>();
    public SupportKind Support { get; init; }
    public ModInfo? Mod { get; init; }
    public string Notes { get; init; } = "";
}

/// <summary>Catalog of the target games, their haptic data source, and how
/// Woojify integrates them. App IDs confirmed from store pages; name
/// matchers provide a fallback when an ID is uncertain.</summary>
public static class GameCatalog
{
    public static readonly IReadOnlyList<CatalogGame> All = new List<CatalogGame>
    {
        new()
        {
            Title = "Blade & Sorcery",
            SteamAppIds = new[] { 629730 },
            NameMatchers = new[] { "blade and sorcery", "blade & sorcery" },
            Support = SupportKind.NativeBhaptics,
            Notes = "Native bHaptics integration. Launch the game - it connects to Woojify automatically. A community mod exists as backup if the native path breaks (see Nexus mod 2301).",
        },
        new()
        {
            Title = "BONELAB",
            SteamAppIds = new[] { 1592190 },
            NameMatchers = new[] { "bonelab" },
            Support = SupportKind.CommunityMod,
            Mod = new ModInfo
            {
                Name = "bHaptics integration for BONELAB",
                Framework = "MelonLoader",
                Url = "https://www.nexusmods.com/bonelab/mods/222",
                Install = "<game>\\Mods\\",
                Notes = "Also on Thunderstore as 'Bonelab_bHaptics' (SoapyScripter). Effects: damage, shooting, holstering.",
            },
        },
        new()
        {
            Title = "Skydance's BEHEMOTH",
            SteamAppIds = new[] { 1707990 },
            NameMatchers = new[] { "behemoth" },
            Support = SupportKind.CommunityMod,
            Mod = new ModInfo
            {
                Name = "bHaptics for Behemoth (floh-bhaptics)",
                Framework = "See project page",
                Url = "https://github.com/floh-bhaptics/floh-bhaptics",
                Install = "per mod instructions",
                Notes = "Unreal Engine 5 title; if the mod gives you trouble, switch this game to Audio Fallback mode.",
            },
        },
        new()
        {
            Title = "UNDERDOGS",
            SteamAppIds = new[] { 2441700 },
            NameMatchers = new[] { "underdogs" },
            Support = SupportKind.NativeBhaptics,
            Notes = "Native bHaptics support (mech impacts, grappling, engine rumble).",
        },
        new()
        {
            Title = "Hellsweeper VR",
            SteamAppIds = new[] { 1384060 },
            NameMatchers = new[] { "hellsweeper" },
            Support = SupportKind.NativeBhaptics,
            Notes = "bHaptics support is built into the game (SteamVR version).",
        },
        new()
        {
            Title = "Until You Fall",
            SteamAppIds = new[] { 844320 },
            NameMatchers = new[] { "until you fall" },
            Support = SupportKind.CommunityMod,
            Mod = new ModInfo
            {
                Name = "bHaptics integration - Until You Fall",
                Framework = "MelonLoader",
                Url = "https://www.nexusmods.com/untilyoufall/mods/1",
                Install = "<game>\\Mods\\",
                Notes = "Effects: blocking, hitting, getting hit, healing, dashing, heartbeat on low health.",
            },
        },
        new()
        {
            Title = "The Wizards - Dark Times: Brotherhood",
            SteamAppIds = new[] { 1103860 },
            NameMatchers = new[] { "wizards" },
            Support = SupportKind.AudioFallback,
            Notes = "No bHaptics integration found (checked 2026-12). Use Audio Fallback mode; a custom Unity mod is on the roadmap.",
        },
        new()
        {
            Title = "Broken Edge",
            SteamAppIds = Array.Empty<int>(),
            NameMatchers = new[] { "broken edge" },
            Support = SupportKind.CommunityMod,
            Mod = new ModInfo
            {
                Name = "bHaptics integration - Broken Edge",
                Framework = "MelonLoader",
                Url = "https://www.nexusmods.com/brokenedge/mods/1",
                Install = "<game>\\Mods\\",
                Notes = "By floh-bhaptics. Also supports TactSleeve (arms) which we fold onto the side zones.",
            },
        },
        new()
        {
            Title = "Skyrim VR",
            SteamAppIds = new[] { 611670 },
            NameMatchers = new[] { "skyrim vr" },
            Support = SupportKind.CommunityMod,
            Mod = new ModInfo
            {
                Name = "bHaptics Tactsuit for Skyrim VR",
                Framework = "SKSE / See mod page",
                Url = "https://www.nexusmods.com/skyrimspecialedition/mods/24486",
                Install = "per mod instructions",
                Notes = "Long-standing community integration; combat, magic, dragon shouts.",
            },
        },
        new()
        {
            Title = "Compass",
            SteamAppIds = new[] { 4381560 },
            NameMatchers = new[] { "compass" },
            Support = SupportKind.AudioFallback,
            Notes = "New Trebuchet flight adventure (2026). No haptics hooks found yet; Audio Fallback does wind, boost and crash effects. Watch for a bHaptics patch.",
        },
        new()
        {
            Title = "Half-Life: Alyx",
            SteamAppIds = new[] { 546560 },
            NameMatchers = new[] { "half-life: alyx", "half-life alyx" },
            Support = SupportKind.CommunityMod,
            Mod = new ModInfo
            {
                Name = "bHaptics Tactsuit integration for Half-Life: Alyx",
                Framework = "VScript (built-in Alyx modding)",
                Url = "https://github.com/bhaptics/bhaptics-half-life-alyx",
                Install = "per repo instructions (also Nexus mod 6)",
                Notes = "Official bHaptics community project: gunfire, enemy hits, heartbeat, gravity gloves.",
            },
        },
        new()
        {
            Title = "No Man's Sky",
            SteamAppIds = new[] { 275850 },
            NameMatchers = new[] { "no man's sky" },
            Support = SupportKind.CommunityMod,
            Mod = new ModInfo
            {
                Name = "NoMansSky_bhaptics_NMSpy",
                Framework = "NMSpy (Python)",
                Url = "https://github.com/floh-bhaptics/NoMansSky_bhaptics_NMSpy",
                Install = "run its 01 Setup.bat",
                Notes = "Memory-read based; effects for ship, mining, combat, storms.",
            },
        },
        new()
        {
            Title = "Minecraft (VR / Flat)",
            SteamAppIds = Array.Empty<int>(),
            NameMatchers = new[] { "minecraft" },
            Support = SupportKind.AudioFallback,
            Notes = "Works today through Audio Fallback (explosions, damage, minecarts, endermen). A dedicated Vivecraft/Fabric bridge mod is on the roadmap.",
        },
        new()
        {
            Title = "Thief VR: Legacy of Shadow",
            SteamAppIds = new[] { 2800080 },
            NameMatchers = new[] { "thief vr" },
            Support = SupportKind.CommunityMod,
            Mod = new ModInfo
            {
                Name = "bHaptics integration - Thief VR",
                Framework = "MelonLoader 0.7.2+",
                Url = "https://www.nexusmods.com/thiefvr/mods/1",
                Install = "<game>\\Mods\\",
                Notes = "16 haptic events.",
            },
        },
        new()
        {
            Title = "Vertigo 2",
            SteamAppIds = new[] { 1668620 },
            NameMatchers = new[] { "vertigo 2" },
            Support = SupportKind.NativeBhaptics,
            Notes = "bHaptics support is built right into the game.",
        },
    };

    public static CatalogGame? MatchSteamApp(int appId)
        => All.FirstOrDefault(g => g.SteamAppIds.Contains(appId));

    public static CatalogGame? MatchName(string installedName)
    {
        var n = installedName.Trim().ToLowerInvariant();
        return All.FirstOrDefault(g => g.NameMatchers.Any(m => n.Contains(m)));
    }
}
