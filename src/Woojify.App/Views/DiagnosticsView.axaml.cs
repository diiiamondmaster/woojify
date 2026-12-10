using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Woojify.App.Services;

namespace Woojify.App.Views;

public partial class DiagnosticsView : UserControl
{
    public DiagnosticsView()
    {
        InitializeComponent();
    }

    private async void OnRunTests(object? sender, RoutedEventArgs e)
    {
        TestSummary.Text = "running...";
        Results.ItemsSource = null;
        var results = await Task.Run(() => Woojify.Core.Diagnostics.SelfTest.RunAll());
        Results.ItemsSource = results.Select(r =>
            $"[{(r.Pass ? "PASS" : "FAIL")}] {r.Name} ({r.Ms:0} ms) {r.Detail}").ToList();
        var failed = results.Count(r => !r.Pass);
        TestSummary.Text = failed == 0
            ? $"ALL {results.Count} SELF-TESTS PASSED - pipeline healthy."
            : $"{failed} of {results.Count} tests FAILED. Send the log file with your bug report.";
        RefreshStats();
    }

    private void RefreshStats()
    {
        var s = AppServices.Instance;
        var b = s.Runtime.Bhaptics;
        StatsText.Text = $"bHaptics server: {(b.IsRunning ? $"running on {b.Port}" : "STOPPED")}\n" +
                         $"messages: {b.TotalMessages}   events dispatched: {b.TotalEvents}   parse failures: {b.ParseFailures}\n" +
                         $"engine: accepted {s.Runtime.Engine.Stats.EventsAccepted}, dropped {s.Runtime.Engine.Stats.DroppedSafe()}\n" +
                         $"audio output: {(s.Audio.OutputActive ? s.Audio.ActiveDeviceName : "stopped")}   fallback: {(s.Runtime.AudioFallback != null ? "on" : "off")}";
        LogList.ItemsSource = Core.Util.Log.Tail(80);
    }

    private void OnOpenLogs(object? sender, RoutedEventArgs e)
        => OpenFolder(AppSettings.DataFolder);

    private void OnOpenAudition(object? sender, RoutedEventArgs e)
    {
        var audition = Path.Combine(AppSettings.DataFolder, "audition");
        if (!Directory.Exists(audition) || Directory.GetFiles(audition, "*.wav").Length == 0)
        {
            TestSummary.Text = "generating audition pack (about 10 s)...";
            Task.Run(() =>
            {
                var files = Core.Audio.AuditionPack.GenerateTo(audition);
                Dispatcher.UIThread.Post(() =>
                {
                    TestSummary.Text = $"Audition pack ready: {files.Count} WAVs. Play them through the vest to hear the effects.";
                    OpenFolder(audition);
                });
            });
        }
        else OpenFolder(audition);
    }

    private static void OpenFolder(string path)
    {
        if (!Directory.Exists(path)) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch { }
    }

    private void InitializeComponent() => Avalonia.Markup.Xaml.AvaloniaXamlLoader.Load(this);
}

internal static class StatsExt
{
    public static long DroppedSafe(this Woojify.Core.Haptics.EngineStats s) => s.EventsDropped;
}
