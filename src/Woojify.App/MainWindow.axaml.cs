using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Woojify.App.Services;

namespace Woojify.App;

public partial class MainWindow : Window
{
    private readonly Avalonia.Threading.DispatcherTimer _statusTimer =
        new() { Interval = TimeSpan.FromMilliseconds(500) };

    public MainWindow()
    {
        InitializeComponent();
        Nav.SelectedIndex = 0;
        Nav.SelectionChanged += (_, _) => SwitchPage();
        VersionLabel.Text = "v" + AppServices.AppVersion;

        _statusTimer.Tick += (_, _) => RefreshStatus();
        _statusTimer.Start();
        RefreshStatus();
    }

    private void SwitchPage()
    {
        var idx = Nav.SelectedIndex;
        PageDashboard.IsVisible = idx == 0;
        PageGames.IsVisible = idx == 1;
        PageTune.IsVisible = idx == 2;
        PageCalibrate.IsVisible = idx == 3;
        PageAudio.IsVisible = idx == 4;
        PageUpdates.IsVisible = idx == 5;
        PageDiagnostics.IsVisible = idx == 6;

        // Give pages a nudge when shown so they refresh their state.
        switch (idx)
        {
            case 1: PageGames.OnShown(); break;
            case 2: PageTune.OnShown(); break;
            case 4: PageAudio.OnShown(); break;
            case 5: PageUpdates.OnShown(); break;
        }
    }

    private void RefreshStatus()
    {
        var s = AppServices.Instance;
        bool serverUp = s.Runtime.Bhaptics.IsRunning;
        ServerStatus.Text = serverUp
            ? $"bHaptics stand-in: ws://localhost:{s.Runtime.Bhaptics.Port} (running)"
            : "bHaptics stand-in: STOPPED (port in use?)";
        VestStatus.Text = s.Audio.OutputActive
            ? $"vest output: {s.Audio.ActiveDeviceName}"
            : "vest output: not started";

        var games = s.Runtime.Bhaptics.CurrentGames().Count;
        StatusLeft.Text = serverUp
            ? $"listening on {s.Runtime.Bhaptics.Port} - {games} game(s) connected - {s.Runtime.Engine.Stats.EventsAccepted} events"
            : "server stopped - check Diagnostics";
        StatusRight.Text = $"engine voices: {s.Runtime.Engine.Stats.ActiveVoices}";
    }

    private void InitializeComponent()
    {
        Avalonia.Markup.Xaml.AvaloniaXamlLoader.Load(this);
    }
}
