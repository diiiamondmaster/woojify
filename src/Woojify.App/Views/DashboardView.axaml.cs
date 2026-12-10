using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Interactivity;
using Avalonia.Media;
using Woojify.Core.Haptics;
using Woojify.App.Services;

namespace Woojify.App.Views;

public partial class DashboardView : UserControl
{
    private readonly Avalonia.Threading.DispatcherTimer _timer =
        new() { Interval = TimeSpan.FromMilliseconds(66) };
    private readonly List<string> _activity = new();
    private const int MaxLines = 200;

    public DashboardView()
    {
        InitializeComponent();
        var s = AppServices.Instance;
        s.Activity += OnActivity;
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
    }

    private void OnActivity(string who, string what)
    {
        lock (_activity)
        {
            _activity.Add($"[{DateTime.Now:HH:mm:ss}] {who}: {what}");
            while (_activity.Count > MaxLines) _activity.RemoveAt(0);
        }
    }

    private void Refresh()
    {
        var s = AppServices.Instance;
        var rt = s.Runtime;
        var games = rt.Bhaptics.CurrentGames();
        ServerText.Text = rt.Bhaptics.IsRunning
            ? $"bHaptics stand-in running on ws://localhost:{rt.Bhaptics.Port}"
            : "bHaptics stand-in STOPPED - see Diagnostics";
        GamesText.Text = games.Count == 0
            ? "Games connected: 0 (launch a supported game)"
            : "Games connected: " + string.Join(", ", games.Select(g => g.AppName).Distinct());
        MsgText.Text = $"messages: {rt.Bhaptics.TotalMessages}  events: {rt.Bhaptics.TotalEvents}  parse failures: {rt.Bhaptics.ParseFailures}";

        VestText.Text = s.Audio.OutputActive ? s.Audio.ActiveDeviceName : "not started";
        VestHint.IsVisible = !s.Audio.OutputActive;

        var stats = rt.Engine.Stats;
        EngineText.Text = $"events accepted: {stats.EventsAccepted}  dropped: {stats.EventsDropped}";
        VoicesText.Text = $"active voices: {stats.ActiveVoices} / {HapticEngine.MaxVoices}";

        // Body heatmap.
        var levels = rt.Engine.ZoneLevels;
        SetLevel(DotFrontLeft, levels[(int)Zone.FrontLeft]);
        SetLevel(DotFrontRight, levels[(int)Zone.FrontRight]);
        SetLevel(DotSideLeft, levels[(int)Zone.SideLeft]);
        SetLevel(DotSideRight, levels[(int)Zone.SideRight]);
        SetLevel(DotBackLeft, levels[(int)Zone.BackLeft]);
        SetLevel(DotBackRight, levels[(int)Zone.BackRight]);

        lock (_activity)
        {
            var scroll = _activity.Count > 0;
            ActivityList.ItemsSource = _activity.TakeLast(80).ToList();
            if (scroll) ActivityList.ScrollIntoView(ActivityList.ItemCount - 1);
        }
    }

    private static void SetLevel(Ellipse dot, float level)
    {
        var l = Math.Clamp(level, 0f, 1f);
        byte g = (byte)(30 + 200 * l);
        byte r = (byte)(40 + 180 * l);
        dot.Fill = new SolidColorBrush(Color.FromRgb(r, g, 60));
    }

    private void OnTestAll(object? sender, RoutedEventArgs e)
    {
        var eng = AppServices.Instance.Runtime.Engine;
        foreach (var z in Enum.GetValues<Zone>())
            eng.Submit(new HapticEvent(z, 0.8f, 120, EventCategory.Melee));
    }

    private void OnTestHeartbeat(object? sender, RoutedEventArgs e)
    {
        var eng = AppServices.Instance.Runtime.Engine;
        eng.Submit(new HapticEvent(Zone.BackLeft, 0.7f, 130, EventCategory.Heartbeat));
        eng.Submit(new HapticEvent(Zone.BackRight, 0.7f, 130, EventCategory.Heartbeat));
    }

    private void OnTestSweep(object? sender, RoutedEventArgs e)
    {
        var eng = AppServices.Instance.Runtime.Engine;
        var seq = new[] { Zone.FrontLeft, Zone.SideLeft, Zone.BackLeft, Zone.BackRight, Zone.SideRight, Zone.FrontRight };
        Task.Run(async () =>
        {
            foreach (var z in seq)
            {
                eng.Submit(new HapticEvent(z, 0.85f, 140, EventCategory.Gunfire));
                await Task.Delay(190);
            }
        });
    }

    private void InitializeComponent() => Avalonia.Markup.Xaml.AvaloniaXamlLoader.Load(this);
}
