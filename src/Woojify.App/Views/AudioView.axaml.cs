using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Woojify.Core.Haptics;
using Woojify.App.Services;

namespace Woojify.App.Views;

public partial class AudioView : UserControl
{
    private List<AudioHost.DeviceInfo> _devices = new();
    private readonly Stopwatch _latencyClock = new();

    public AudioView()
    {
        InitializeComponent();
        FallbackToggle.IsCheckedChanged += (_, _) => ApplyFallback();
        Sensitivity.ValueChanged += (_, _) =>
        {
            var s = AppServices.Instance;
            s.Settings.FallbackSensitivity = (float)Sensitivity.Value;
            s.Settings.Save();
            if (s.Runtime.AudioFallback != null) s.Runtime.AudioFallback.Sensitivity = (float)Sensitivity.Value;
        };
        OnShown();
    }

    public void OnShown()
    {
        var s = AppServices.Instance;

        _devices = AudioHost.ListOutputDevices();
        DeviceCombo.ItemsSource = _devices.Count == 0
            ? new List<string> { "no audio devices found" }
            : _devices.Select(d => d.Name).ToList();
        if (!string.IsNullOrEmpty(s.Settings.VestDeviceId))
        {
            var match = _devices.FindIndex(d => d.Id == s.Settings.VestDeviceId);
            DeviceCombo.SelectedIndex = match >= 0 ? match : 0;
        }
        else
        {
            DeviceCombo.SelectedIndex = _devices.Count > 0 ? 0 : -1;
        }

        BufferCombo.SelectedIndex = s.Settings.BufferMs switch
        {
            <= 25 => 0,
            >= 60 => 2,
            _ => 1,
        };

        LoopbackCombo.ItemsSource = _devices.Select(d => d.Name).ToList();
        if (!string.IsNullOrEmpty(s.Settings.LoopbackDeviceId))
        {
            var idx = _devices.FindIndex(d => d.Id == s.Settings.LoopbackDeviceId);
            LoopbackCombo.SelectedIndex = idx >= 0 ? idx : 0;
        }
        else LoopbackCombo.SelectedIndex = 0;

        FallbackToggle.IsChecked = s.Settings.AudioFallbackEnabled;
        Sensitivity.Value = s.Settings.FallbackSensitivity;

        RefreshStatus();
    }

    private void RefreshStatus()
    {
        var s = AppServices.Instance;
        OutputStatus.Text = s.Audio.OutputActive
            ? $"Running: {s.Audio.ActiveDeviceName} at {s.Audio.SampleRate} Hz"
            : "Output stopped.";
    }

    private void OnStart(object? sender, RoutedEventArgs e)
    {
        if (DeviceCombo.SelectedIndex < 0 || _devices.Count == 0) return;
        var buffer = BufferCombo.SelectedIndex switch
        {
            0 => 20,
            2 => 80,
            _ => 40,
        };
        var dev = _devices[DeviceCombo.SelectedIndex];
        try
        {
            AppServices.Instance.SetVestDevice(dev.Id, dev.Name, buffer);
            RefreshStatus();
        }
        catch (Exception ex)
        {
            OutputStatus.Text = $"Failed to start: {ex.Message}";
        }
    }

    private void OnStop(object? sender, RoutedEventArgs e)
    {
        var s = AppServices.Instance;
        s.Settings.VestDeviceId = "";
        s.Settings.VestDeviceName = "";
        s.Settings.Save();
        s.Audio.StopOutput();
        RefreshStatus();
    }

    private void OnToneL(object? sender, RoutedEventArgs e)
        => AppServices.Instance.Audio.PlayCalibrationTone(85, 0, 900);

    private void OnToneR(object? sender, RoutedEventArgs e)
        => AppServices.Instance.Audio.PlayCalibrationTone(85, 1, 900);

    private void OnPulseBack(object? sender, RoutedEventArgs e)
    {
        var eng = AppServices.Instance.Runtime.Engine;
        eng.Submit(new HapticEvent(Zone.BackLeft, 0.9f, 180, EventCategory.Impact));
        eng.Submit(new HapticEvent(Zone.BackRight, 0.9f, 180, EventCategory.Impact));
    }

    private void OnTour(object? sender, RoutedEventArgs e)
    {
        var eng = AppServices.Instance.Runtime.Engine;
        var seq = new[] { Zone.FrontLeft, Zone.FrontRight, Zone.SideLeft, Zone.SideRight, Zone.BackLeft, Zone.BackRight };
        Task.Run(async () =>
        {
            foreach (var z in seq)
            {
                eng.Submit(new HapticEvent(z, 0.85f, 160, EventCategory.Melee));
                await Task.Delay(220);
            }
        });
    }

    private void ApplyFallback()
    {
        var s = AppServices.Instance;
        s.Settings.AudioFallbackEnabled = FallbackToggle.IsChecked == true;
        if (LoopbackCombo.SelectedIndex >= 0 && _devices.Count > 0)
        {
            var dev = _devices[Math.Clamp(LoopbackCombo.SelectedIndex, 0, _devices.Count - 1)];
            // Don't feed the analyzer its own output; but the loopback device
            // is typically the headphones, so trust the user's choice.
            s.Settings.LoopbackDeviceId = dev.Id;
        }
        s.Settings.Save();
        s.ApplyFallbackMode();
    }

    private void OnLatencyFire(object? sender, RoutedEventArgs e)
    {
        _latencyClock.Restart();
        var eng = AppServices.Instance.Runtime.Engine;
        eng.Submit(new HapticEvent(Zone.BackLeft, 1f, 120, EventCategory.Impact));
        eng.Submit(new HapticEvent(Zone.BackRight, 1f, 120, EventCategory.Impact));
        LatencyText.Text = "Waiting for you to feel it...";
    }

    private void OnLatencyFelt(object? sender, RoutedEventArgs e)
    {
        if (!_latencyClock.IsRunning) return;
        _latencyClock.Stop();
        LatencyText.Text = _latencyClock.ElapsedMilliseconds switch
        {
            < 150 => $"{_latencyClock.ElapsedMilliseconds} ms - suspiciously fast (faster than human reaction). Suspicious.",
            < 300 => $"{_latencyClock.ElapsedMilliseconds} ms - excellent for Bluetooth.",
            < 500 => $"{_latencyClock.ElapsedMilliseconds} ms - typical for Windows Bluetooth (SBC).",
            _ => $"{_latencyClock.ElapsedMilliseconds} ms - high. Try re-pairing the vest, disable other BT devices, or try the 3.5 mm cable.",
        };
    }

    private void InitializeComponent() => Avalonia.Markup.Xaml.AvaloniaXamlLoader.Load(this);
}
