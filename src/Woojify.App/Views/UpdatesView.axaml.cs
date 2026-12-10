using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Woojify.Core.Update;
using Woojify.App.Services;

namespace Woojify.App.Views;

public partial class UpdatesView : UserControl
{
    private ReleaseInfo? _release;
    private ReleaseAsset? _asset;

    public UpdatesView()
    {
        InitializeComponent();
    }

    public void OnShown()
    {
        CurrentVersionText.Text = $"Current version: v{AppServices.AppVersion}";
    }

    private async void OnCheck(object? sender, RoutedEventArgs e)
    {
        CheckStatus.Text = "checking...";
        try
        {
            var updater = AppServices.Instance.CreateUpdater();
            _release = await updater.FetchLatestReleaseAsync();
            if (_release == null)
            {
                CheckStatus.Text = "no releases found";
                return;
            }

            ReleaseTitle.Text = $"{_release.Name} (published {_release.PublishedAt:yyyy-MM-dd})";
            ReleaseNotes.Text = _release.Notes;
            ReleaseTitle.IsVisible = true;
            ReleaseNotes.IsVisible = true;

            var newer = GitHubUpdater.IsNewer(_release.Tag, "v" + AppServices.AppVersion);
            _asset = _release.Assets.FirstOrDefault(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                     ?? _release.Assets.FirstOrDefault();

            if (newer && _asset != null)
            {
                CheckStatus.Text = $"new version available: {_release.Tag}";
                DownloadBtn.IsVisible = true;
            }
            else if (_release.Tag == "v" + AppServices.AppVersion)
            {
                CheckStatus.Text = "you are up to date";
                DownloadBtn.IsVisible = false;
            }
            else
            {
                CheckStatus.Text = $"latest is {_release.Tag}, you are on v{AppServices.AppVersion} (channel build)";
                DownloadBtn.IsVisible = _asset != null;
            }
        }
        catch (Exception ex)
        {
            CheckStatus.Text = $"check failed: {ex.Message}";
        }
    }

    private async void OnDownload(object? sender, RoutedEventArgs e)
    {
        if (_release == null || _asset == null) return;
        DownloadBtn.IsEnabled = false;
        Progress.IsVisible = true;
        ProgressText.IsVisible = true;

        try
        {
            var s = AppServices.Instance;
            var downloads = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Woojify", "downloads");
            Directory.CreateDirectory(downloads);
            var zipPath = Path.Combine(downloads, _asset.Name);

            var updater = s.CreateUpdater();
            var progress = new Progress<(long received, long total)>(p =>
            {
                if (p.total > 0)
                {
                    Progress.Value = 100.0 * p.received / p.total;
                    ProgressText.Text = $"{p.received / 1024 / 1024} / {p.total / 1024 / 1024} MB";
                }
                else ProgressText.Text = $"{p.received / 1024 / 1024} MB";
            });
            await updater.DownloadAssetAsync(_asset, zipPath, progress);

            var version = _release.Tag.TrimStart('v');
            var appDir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
            var staged = GitHubUpdater.StageUpdate(zipPath, appDir!, version);
            if (!staged.Success)
            {
                ProgressText.Text = $"staging failed: {staged.Message}";
                DownloadBtn.IsEnabled = true;
                return;
            }

            ProgressText.Text = "Update staged. Click to restart and apply.";
            DownloadBtn.Content = "Restart and apply";
            DownloadBtn.IsEnabled = true;
            DownloadBtn.Click -= OnDownload;
            DownloadBtn.Click += (_, _) =>
            {
                try
                {
                    var psi = new ProcessStartInfo("powershell.exe",
                        $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{staged.ApplyScriptPath}\"")
                    {
                        UseShellExecute = true,
                        CreateNoWindow = true,
                    };
                    Process.Start(psi);
                    (TopLevel.GetTopLevel(this) as MainWindow)?.Close();
                    Environment.Exit(0);
                }
                catch (Exception ex)
                {
                    ProgressText.Text = $"restart failed: {ex.Message}";
                }
            };
        }
        catch (Exception ex)
        {
            ProgressText.Text = $"download failed: {ex.Message}";
            DownloadBtn.IsEnabled = true;
        }
    }

    private void InitializeComponent() => Avalonia.Markup.Xaml.AvaloniaXamlLoader.Load(this);
}
