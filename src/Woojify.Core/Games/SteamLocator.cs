using System.Text.RegularExpressions;
using Woojify.Core.Util;

namespace Woojify.Core.Games;

public sealed record InstalledGame(CatalogGame Catalog, string InstallPath, string Name, int AppId);

/// <summary>Finds Steam installations and matches installed games against the
/// catalog. VDF/ACF parsing is pure so it can be tested on any OS; registry /
/// filesystem probing is Windows-only and wrapped defensively.</summary>
public static class SteamLocator
{
    /// <summary>Parse a Steam libraryfolders.vdf and return the library roots.</summary>
    public static List<string> ParseLibraryFolders(string vdfContent)
    {
        var paths = new List<string>();
        if (string.IsNullOrEmpty(vdfContent)) return paths;
        // "path"  "C:\\Program Files (x86)\\Steam"
        foreach (Match m in Regex.Matches(vdfContent, "\"path\"\\s+\"([^\"]+)\""))
        {
            var p = m.Groups[1].Value.Replace("\\\\", "\\").Replace("\\/", "/");
            if (!string.IsNullOrWhiteSpace(p)) paths.Add(p);
        }
        return paths;
    }

    /// <summary>Parse an appmanifest_*.acf and return (appid, name, installdir).</summary>
    public static (int appId, string name, string installDir)? ParseAcfManifest(string acfContent)
    {
        if (string.IsNullOrEmpty(acfContent)) return null;
        string Get(string key)
        {
            var m = Regex.Match(acfContent, $"\"{key}\"\\s+\"([^\"]*)\"");
            return m.Success ? m.Groups[1].Value : "";
        }
        var name = Get("name");
        var dir = Get("installdir");
        if (!int.TryParse(Get("appid"), out var appId)) return null;
        return (appId, name, dir);
    }

    /// <summary>Scan all Steam libraries for manifests and match them against
    /// the Woojify catalog. Never throws.</summary>
    public static List<InstalledGame> DetectInstalledGames(Action<string>? log = null)
    {
        var results = new List<InstalledGame>();
        try
        {
            var steamRoot = FindSteamRoot();
            if (steamRoot == null) { log?.Invoke("Steam root not found"); return results; }

            var vdfPath = Path.Combine(steamRoot, "config", "libraryfolders.vdf");
            if (!File.Exists(vdfPath))
            {
                log?.Invoke($"libraryfolders.vdf missing at {vdfPath}; using steam root only");
                results.AddRange(ScanLibrary(steamRoot));
                return results;
            }

            var libraries = ParseLibraryFolders(File.ReadAllText(vdfPath));
            libraries = libraries.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (!libraries.Contains(steamRoot, StringComparer.OrdinalIgnoreCase))
                libraries.Insert(0, steamRoot);

            foreach (var lib in libraries)
                results.AddRange(ScanLibrary(lib));
        }
        catch (Exception ex)
        {
            log?.Invoke($"Steam scan error: {ex.Message}");
        }
        return results;
    }

    private static List<InstalledGame> ScanLibrary(string libraryRoot)
    {
        var results = new List<InstalledGame>();
        var steamApps = Path.Combine(libraryRoot, "steamapps");
        if (!Directory.Exists(steamApps)) return results;

        foreach (var acf in Directory.GetFiles(steamApps, "appmanifest_*.acf"))
        {
            try
            {
                var parsed = ParseAcfManifest(File.ReadAllText(acf));
                if (parsed is null) continue;
                var (appId, name, dir) = parsed.Value;

                CatalogGame? game = GameCatalog.MatchSteamApp(appId) ?? GameCatalog.MatchName(name);
                if (game == null) continue;

                var installPath = Path.Combine(steamApps, "common", dir);
                if (!Directory.Exists(installPath))
                {
                    // Sometimes installdir differs; fall back to the catalog title.
                    installPath = Path.Combine(steamApps, "common", game.Title);
                    if (!Directory.Exists(installPath)) installPath = Path.Combine(steamApps, "common", dir);
                }
                results.Add(new InstalledGame(game, installPath, name, appId));
            }
            catch { /* skip unreadable manifests */ }
        }
        return results;
    }

    /// <summary>Locate the Steam root via registry (Windows) then common paths.</summary>
    public static string? FindSteamRoot()
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\WOW6432Node\Valve\Steam");
                if (key?.GetValue("InstallPath") is string p && Directory.Exists(p)) return p;
            }
            catch { }
            try
            {
                using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Valve\Steam");
                if (key?.GetValue("InstallPath") is string p && Directory.Exists(p)) return p;
            }
            catch { }
        }
        foreach (var p in new[]
                 {
                     @"C:\Program Files (x86)\Steam",
                     @"C:\Program Files\Steam",
                 })
            if (Directory.Exists(p)) return p;
        return null;
    }
}
