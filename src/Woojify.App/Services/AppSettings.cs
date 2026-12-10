using System.Text.Json;
using Woojify.Core.Util;

namespace Woojify.App.Services;

/// <summary>Persisted app settings (JSON under %APPDATA%\Woojify).</summary>
public sealed class AppSettings
{
    public string VestDeviceId { get; set; } = "";
    public string VestDeviceName { get; set; } = "";
    public string LoopbackDeviceId { get; set; } = "";
    public int BufferMs { get; set; } = 40;             // 20 / 40 / 80
    public bool AudioFallbackEnabled { get; set; } = false;
    public float FallbackSensitivity { get; set; } = 1.0f;
    public bool OscEnabled { get; set; } = true;
    public int BhapticsPort { get; set; } = 15881;
    public bool StartMinimized { get; set; } = false;
    public bool StartWithWindows { get; set; } = false;
    public string ActiveProfile { get; set; } = "Default";

    private static string SettingsPath => Path.Combine(DataFolder, "settings.json");
    public static string DataFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Woojify");

    private static readonly JsonSerializerOptions Opts = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath)) ?? new AppSettings();
        }
        catch (Exception ex) { Log.Warn($"settings load failed: {ex.Message}"); }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(DataFolder);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this, Opts));
        }
        catch (Exception ex) { Log.Warn($"settings save failed: {ex.Message}"); }
    }
}
