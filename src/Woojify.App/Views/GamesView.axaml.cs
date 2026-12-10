using System.Diagnostics;
using System.IO.Compression;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Woojify.Core.Games;
using Woojify.Core.Haptics;
using Woojify.App.Services;

namespace Woojify.App.Views;

public partial class GamesView : UserControl
{
    private CatalogGame? _selected;
    private TextBlock? _liveStatus;
    private readonly Avalonia.Threading.DispatcherTimer _liveTimer =
        new() { Interval = TimeSpan.FromSeconds(2) };

    public GamesView()
    {
        InitializeComponent();
        GameList.SelectionChanged += (_, _) => ShowSelected();
        AppServices.Instance.InstalledGamesChanged += () => Dispatcher.UIThread.Post(OnShown);
        _liveTimer.Tick += (_, _) => RefreshLiveStatus();
        _liveTimer.Start();
    }

    /// <summary>Is this game currently talking to Woojify? Matches the
    /// connected client's app id / name against the catalog matchers.</summary>
    private void RefreshLiveStatus()
    {
        if (_liveStatus == null || _selected == null) return;
        var connected = AppServices.Instance.Runtime.Bhaptics.CurrentGames();
        var match = connected.FirstOrDefault(g =>
            _selected.NameMatchers.Any(m => g.AppName.ToLowerInvariant().Contains(m)) ||
            g.AppName.ToLowerInvariant().Contains(_selected.Title.ToLowerInvariant()));
        _liveStatus.Text = match != null
            ? $"LIVE: this game is talking to Woojify ({match.MessagesReceived} messages, last {match.LastSeen:HH:mm:ss})"
            : "Waiting for this game to talk (launch it, or finish the mod install above)";
        _liveStatus.Opacity = match != null ? 1.0 : 0.7;
    }

    public void OnShown() => LoadList();

    private void LoadList()
    {
        var s = AppServices.Instance;
        var items = new List<string>();
        foreach (var g in GameCatalog.All)
        {
            var found = s.InstalledGames.ContainsKey(g.Title);
            items.Add(found ? $"[FOUND] {g.Title}" : g.Title);
        }
        GameList.ItemsSource = items;
    }

    private void OnRescan(object? sender, RoutedEventArgs e)
    {
        GameList.ItemsSource = new List<string> { "scanning..." };
        Task.Run(() => AppServices.Instance.RescanSteam());
    }

    private void ShowSelected()
    {
        var idx = GameList.SelectedIndex;
        if (idx < 0 || idx >= GameCatalog.All.Count) return;
        _selected = GameCatalog.All[idx];
        var s = AppServices.Instance;
        s.InstalledGames.TryGetValue(_selected.Title, out var installed);

        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = _selected.Title, FontSize = 22, FontWeight = FontWeight.Bold });

        var kind = _selected.Support switch
        {
            SupportKind.NativeBhaptics => "NATIVE bHaptics - nothing to install. Launch the game; Woojify answers on port 15881 and receives every haptic event.",
            SupportKind.CommunityMod => "COMMUNITY MOD - install the mod once (below); it sends bHaptics data that Woojify picks up.",
            _ => "AUDIO FALLBACK - no event hook (yet). Woojify listens to the game's audio and derives impacts, bass and stereo direction. Works today, less precise.",
        };
        panel.Children.Add(new TextBlock { Text = kind, TextWrapping = TextWrapping.Wrap, Opacity = 0.85 });

        panel.Children.Add(new TextBlock { Text = installed != null ? $"Detected: {installed.InstallPath}" : "Not detected in Steam libraries", TextWrapping = TextWrapping.Wrap, Opacity = 0.7 });

        if (_selected.Mod != null)
        {
            panel.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x24, 0x2A, 0x2F)),
                CornerRadius = new Avalonia.CornerRadius(8),
                Padding = new Avalonia.Thickness(12),
                Child = new StackPanel { Spacing = 6 }.Also(b =>
                {
                    b.Children.Add(new TextBlock { Text = "Integration mod", FontSize = 15, FontWeight = FontWeight.SemiBold });
                    b.Children.Add(new TextBlock { Text = _selected.Mod.Name, TextWrapping = TextWrapping.Wrap });
                    b.Children.Add(new TextBlock { Text = $"Framework: {_selected.Mod.Framework}", Opacity = 0.7 });
                    if (!string.IsNullOrEmpty(_selected.Mod.Install))
                        b.Children.Add(new TextBlock { Text = $"Files go to: {_selected.Mod.Install}", TextWrapping = TextWrapping.Wrap, Opacity = 0.7 });
                    if (!string.IsNullOrEmpty(_selected.Mod.Notes))
                        b.Children.Add(new TextBlock { Text = _selected.Mod.Notes, TextWrapping = TextWrapping.Wrap, Opacity = 0.7, FontSize = 12 });
                    var link = new Button { Content = "Open mod download page" };
                    link.Click += (_, _) => OpenUrl(_selected.Mod!.Url);
                    b.Children.Add(link);
                })
            });
        }

        if (installed != null)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            var b1 = new Button { Content = "Open game folder" };
            b1.Click += (_, _) => OpenFolder(installed.InstallPath);
            var b2 = new Button { Content = "Install mod zip..." };
            b2.Click += (_, _) => InstallModZip(installed);
            row.Children.Add(b1);
            row.Children.Add(b2);
            panel.Children.Add(row);
        }

        if (!string.IsNullOrEmpty(_selected.Notes))
            panel.Children.Add(new TextBlock { Text = _selected.Notes, TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.75 });

        var status = new TextBlock { Text = "Waiting for this game to talk...", Opacity = 0.7 };
        panel.Children.Add(status);
        _liveStatus = status;
        _ = _liveTimer;   // timer started in ctor; ensure status refreshes
        RefreshLiveStatus();

        var scroll = new ScrollViewer { Content = panel };
        Detail.Children.Clear();
        Detail.Children.Add(scroll);
    }

    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Core.Util.Log.Warn($"open url failed: {ex.Message}"); }
    }

    private static void OpenFolder(string path)
    {
        if (!Directory.Exists(path)) return;
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true }); }
        catch { }
    }

    /// <summary>Drop a downloaded mod zip on the game: extracts and copies
    /// plugin files into the framework's folder inside the game directory.</summary>
    private async void InstallModZip(InstalledGame installed)
    {
        var mod = _selected?.Mod;
        if (mod == null) return;

        var picker = new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = $"Pick the {mod.Name} zip you downloaded",
            AllowMultiple = false,
            FileTypeFilter = new List<Avalonia.Platform.Storage.FilePickerFileType>
            {
                new("Zip archive") { Patterns = new List<string> { "*.zip" } },
            },
        };
        var files = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFilePickerAsync(picker);
        if (files.Count == 0) return;
        var zipPath = files[0].Path is { IsAbsoluteUri: true, IsFile: true } u ? u.LocalPath : null;
        if (zipPath == null) return;

        try
        {
            var targetDir = mod.Framework.Contains("BepInEx")
                ? Path.Combine(installed.InstallPath, "plugins")
                : Path.Combine(installed.InstallPath, "Mods");
            Directory.CreateDirectory(targetDir);

            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue; // skip folders
                var dest = Path.Combine(targetDir, entry.Name);
                entry.ExtractToFile(dest, overwrite: true);
            }
            Core.Util.Log.Info($"installed mod files from {Path.GetFileName(zipPath)} into {targetDir}");
            _liveStatus!.Text = $"Installed into {targetDir}. Launch the game - this turns green when it connects.";
        }
        catch (Exception ex)
        {
            Core.Util.Log.Error($"mod install failed: {ex.Message}");
            _liveStatus!.Text = $"Install failed: {ex.Message} (see logs)";
        }
    }
}

internal static class UiExt
{
    public static T Also<T>(this T obj, Action<T> action)
    {
        action(obj);
        return obj;
    }
}
