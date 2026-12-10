using System.Collections.Concurrent;
using Woojify.Core.Games;
using Woojify.Core.Haptics;
using Woojify.Core.Runtime;
using Woojify.Core.Update;
using Woojify.Core.Util;

namespace Woojify.App.Services;

/// <summary>Composition root: owns the runtime, audio host, settings,
/// profile store, Steam scan results and the UI activity feed. One instance
/// per app, accessible everywhere.</summary>
public sealed class AppServices
{
    public static AppServices Instance { get; } = new();

    public AppSettings Settings { get; private set; } = new();
    public WoojifyRuntime Runtime { get; private set; } = null!;
    public AudioHost Audio { get; private set; } = null!;
    public ProfileStore Profiles { get; private set; } = null!;

    public CalibrationProfile CurrentProfile { get; private set; } = CalibrationProfile.CreateDefault();

    /// <summary>Latest Steam scan results (keyed by catalog title).</summary>
    public IReadOnlyDictionary<string, InstalledGame> InstalledGames => _installed;
    private readonly ConcurrentDictionary<string, InstalledGame> _installed = new();

    /// <summary>UI activity feed (source -> message), most recent last.</summary>
    public event Action<string, string>? Activity;
    public event Action? InstalledGamesChanged;

    public string ProfilesFolder => Path.Combine(AppSettings.DataFolder, "profiles");
    public static string AppVersion =>
        typeof(AppServices).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    private bool _initialized;

    public void Initialize()
    {
        if (_initialized) return;
        _initialized = true;   // set first: a partially-initialized app must
                               // not re-run Initialize and double-bind events

        try
        {
            Directory.CreateDirectory(AppSettings.DataFolder);
            Directory.CreateDirectory(ProfilesFolder);
            Log.SetFile(Path.Combine(AppSettings.DataFolder, "woojify.log"));
        }
        catch { /* storage unavailable: keep running with in-memory state */ }
        Log.Info($"=== Woojify {AppVersion} starting ===");

        Settings = AppSettings.Load();
        Runtime = new WoojifyRuntime(bhapticsPort: Settings.BhapticsPort,
                                     oscPort: Settings.OscEnabled ? 9000 : 0);
        Audio = new AudioHost(Runtime.Engine);
        Profiles = new ProfileStore(ProfilesFolder);

        Runtime.Activity += (who, what) => Activity?.Invoke(who, what);

        LoadProfile(string.IsNullOrEmpty(Settings.ActiveProfile) ? "Default" : Settings.ActiveProfile);

        // Start the bHaptics stand-in immediately so games can connect any time.
        try
        {
            Runtime.StartConnectors(48000, Settings.OscEnabled);
        }
        catch (Exception ex)
        {
            Log.Error($"failed to start bHaptics server on port {Settings.BhapticsPort}: {ex.Message}. " +
                      "Another bHaptics Player may be running - close it, or change the port in settings.");
        }

        // Restore last audio setup.
        if (!string.IsNullOrEmpty(Settings.VestDeviceId))
        {
            try { Audio.StartOutput(Settings.VestDeviceId, Settings.BufferMs); }
            catch (Exception ex) { Log.Warn($"could not restore vest output: {ex.Message}"); }
        }

        ApplyFallbackMode();

        // Steam scan in the background.
        Task.Run(() =>
        {
            var found = SteamLocator.DetectInstalledGames(msg => Log.Info($"steam: {msg}"));
            foreach (var g in found)
            {
                _installed[g.Catalog.Title] = g;
                Log.Info($"steam: found {g.Catalog.Title} -> {g.InstallPath}");
            }
            InstalledGamesChanged?.Invoke();
        });
    }

    public void RescanSteam()
    {
        var found = SteamLocator.DetectInstalledGames(msg => Log.Info($"steam: {msg}"));
        _installed.Clear();
        foreach (var g in found)
        {
            _installed[g.Catalog.Title] = g;
            Log.Info($"steam: found {g.Catalog.Title} -> {g.InstallPath}");
        }
        InstalledGamesChanged?.Invoke();
    }

    public void SetVestDevice(string id, string name, int bufferMs)
    {
        Settings.VestDeviceId = id;
        Settings.VestDeviceName = name;
        Settings.BufferMs = bufferMs;
        Settings.Save();
        Audio.StartOutput(id, bufferMs);
        ApplyFallbackMode();
    }

    public void ApplyFallbackMode()
    {
        if (Settings.AudioFallbackEnabled)
        {
            try
            {
                Runtime.EnableAudioFallback();
                Runtime.AudioFallback!.Sensitivity = Settings.FallbackSensitivity;
                var loopbackId = string.IsNullOrEmpty(Settings.LoopbackDeviceId)
                    ? Settings.VestDeviceId // harmless default; user should pick headphones
                    : Settings.LoopbackDeviceId;
                if (!string.IsNullOrEmpty(loopbackId))
                    Audio.StartLoopback(loopbackId, Runtime.AudioFallback!);
            }
            catch (Exception ex) { Log.Warn($"fallback mode: {ex.Message}"); }
        }
        else
        {
            Audio.StopLoopback();
            Runtime.DisableAudioFallback();
        }
    }

    public void LoadProfile(string name)
    {
        var profile = Profiles.LoadAll().FirstOrDefault(p =>
            string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        CurrentProfile = profile ?? CalibrationProfile.CreateDefault(name);
        Runtime.Engine.SetProfile(CurrentProfile);
        Settings.ActiveProfile = CurrentProfile.Name;
        Settings.Save();
        Log.Info($"profile active: {CurrentProfile.Name}");
    }

    public void SaveCurrentProfile()
    {
        Runtime.Engine.SetProfile(CurrentProfile);
        Profiles.Save(CurrentProfile);
        Settings.ActiveProfile = CurrentProfile.Name;
        Settings.Save();
        Activity?.Invoke("profile", $"saved profile '{CurrentProfile.Name}'");
    }

    public void UpdateProfile(CalibrationProfile profile)
    {
        CurrentProfile = profile;
        Runtime.Engine.SetProfile(profile);
    }

    public GitHubUpdater CreateUpdater() => Runtime.CreateUpdater();
    public void Shutdown()
    {
        try
        {
            Audio.Dispose();
            Runtime.Dispose();
            Settings.Save();
            Log.Info("=== Woojify shutdown ===");
        }
        catch { }
    }
}

public static class RuntimeFallbackExt
{
    public static void StartFallbackAnalyzer(this WoojifyRuntime rt) => rt.EnableAudioFallback();
    public static void StopFallbackAnalyzer(this WoojifyRuntime rt) => rt.DisableAudioFallback();
}
