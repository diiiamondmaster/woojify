using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Woojify.Core.Haptics;
using Woojify.App.Services;

namespace Woojify.App.Views;

/// <summary>Guided calibration: for each of the 6 zones we play a probe
/// aimed at that zone; the user reports where it was actually felt. The
/// wizard nudges pan/frequency toward the reported location, saving the
/// result as the 'Calibrated' profile.</summary>
public partial class CalibrateView : UserControl
{
    private static readonly string[] ZoneNames = { "LEFT CHEST", "RIGHT CHEST", "LEFT SIDE", "RIGHT SIDE", "LEFT BACK", "RIGHT BACK" };
    private readonly Zone[] _probeOrder =
        { Zone.FrontLeft, Zone.FrontRight, Zone.SideLeft, Zone.SideRight, Zone.BackLeft, Zone.BackRight };

    private int _step = -1;
    private CalibrationProfile? _work;
    private readonly Dictionary<Zone, Zone> _feltMap = new();
    private readonly Dictionary<Zone, bool> _weakZones = new();

    public CalibrateView()
    {
        InitializeComponent();
        BuildFeltGrid();
    }

    private void BuildFeltGrid()
    {
        var allZones = new[] { Zone.FrontLeft, Zone.FrontRight, Zone.SideLeft, Zone.SideRight, Zone.BackLeft, Zone.BackRight };
        var labels = new Dictionary<Zone, string>
        {
            [Zone.FrontLeft] = "Left chest", [Zone.FrontRight] = "Right chest",
            [Zone.SideLeft] = "Left side", [Zone.SideRight] = "Right side",
            [Zone.BackLeft] = "Left back", [Zone.BackRight] = "Right back",
        };
        foreach (var z in allZones)
        {
            var btn = new Button
            {
                Content = labels[z],
                MinHeight = 42,
                Margin = new Avalonia.Thickness(4),
            };
            btn.Click += (_, _) => OnFelt(z);
            Grid.SetColumn(btn, ((int)z) % 3);
            Grid.SetRow(btn, ((int)z) / 3);
            FeltGrid.Children.Add(btn);
        }
        // ensure 2 rows
        FeltGrid.RowDefinitions.Add(new RowDefinition());
        FeltGrid.RowDefinitions.Add(new RowDefinition());
    }

    private void OnStart(object? sender, RoutedEventArgs e)
    {
        if (!AppServices.Instance.Audio.OutputActive)
        {
            StepBody.Text = "Vest audio output is not running. Open Audio Setup, choose your vest device and start it, then come back.";
            return;
        }
        _work = AppServices.Instance.CurrentProfile.Clone();
        _work.Name = "Calibrated";
        _feltMap.Clear();
        _weakZones.Clear();
        _step = 0;
        StartBtn.IsVisible = false;
        BackBtn.IsVisible = true;
        Progress.IsVisible = true;
        ProbeCard.IsVisible = true;
        ResultCard.IsVisible = false;
        Progress.Maximum = _probeOrder.Length;
        ShowProbe();
    }

    private void OnBack(object? sender, RoutedEventArgs e)
    {
        _step = -1;
        StartBtn.IsVisible = true;
        BackBtn.IsVisible = false;
        Progress.IsVisible = false;
        ProbeCard.IsVisible = false;
    }

    private void ShowProbe()
    {
        if (_step < 0 || _step >= _probeOrder.Length)
        {
            Finish();
            return;
        }
        var zone = _probeOrder[_step];
        ProbeTitle.Text = $"Zone {_step + 1} of 6: aimed at {ZoneNames[(int)zone]}";
        Progress.Value = _step;
        PlayProbe(zone);
    }

    private void PlayProbe(Zone zone)
    {
        var s = AppServices.Instance;
        var freq = _work!.Zones[zone].CarrierHz;
        var channel = _work.Zones[zone].PanLeft >= _work.Zones[zone].PanRight ? 0 : 1;
        // Run off the UI thread: the tone blocks for its duration.
        Task.Run(() => s.Audio.PlayCalibrationTone(freq, channel, 700, 0.85f));
    }

    private void OnPlayProbe(object? sender, RoutedEventArgs e)
    {
        if (_step >= 0 && _step < _probeOrder.Length)
            PlayProbe(_probeOrder[_step]);
    }

    private void OnFelt(Zone felt)
    {
        if (_step < 0 || _step >= _probeOrder.Length) return;
        var aimed = _probeOrder[_step];
        _feltMap[aimed] = felt;
        _step++;
        ShowProbe();
    }

    private void Finish()
    {
        ProbeCard.IsVisible = false;
        ResultCard.IsVisible = true;
        Progress.Value = _probeOrder.Length;

        int correct = _feltMap.Count(kvp => kvp.Key == kvp.Value);
        var fixes = new List<string>();
        foreach (var (aimed, felt) in _feltMap)
        {
            if (aimed == felt) continue;
            // Nudge pan + carrier 30% toward the zone where it was felt.
            var from = _work!.Zones[aimed];
            var to = _work.Zones[felt];
            from.PanLeft = Lerp(from.PanLeft, to.PanLeft, 0.3f);
            from.PanRight = Lerp(from.PanRight, to.PanRight, 0.3f);
            from.CarrierHz = Lerp(from.CarrierHz, to.CarrierHz, 0.3f);
            fixes.Add($"{aimed}: aimed {aimed}, felt {felt} -> steering 30% toward {felt}");
        }

        ResultText.Text = fixes.Count == 0
            ? $"Perfect run: all {correct}/6 probes landed where aimed. Your default profile is already a good match - calibration saved anyway."
            : $"Probes correct: {correct}/6. Applied {fixes.Count} steering correction(s):\n  - " + string.Join("\n  - ", fixes);
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    private void OnSaveResult(object? sender, RoutedEventArgs e)
    {
        if (_work != null)
        {
            AppServices.Instance.UpdateProfile(_work);
            AppServices.Instance.SaveCurrentProfile();
        }
        OnBack(sender, e);
    }

    private void OnDiscard(object? sender, RoutedEventArgs e) => OnBack(sender, e);

    private void InitializeComponent() => Avalonia.Markup.Xaml.AvaloniaXamlLoader.Load(this);
}
