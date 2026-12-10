using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Woojify.Core.Haptics;
using Woojify.App.Services;

namespace Woojify.App.Views;

public partial class TuneView : UserControl
{
    private CalibrationProfile _p = CalibrationProfile.CreateDefault();

    private sealed class ZoneUi
    {
        public Zone Zone;
        public required Slider Gain, Carrier, Pan;
        public required TextBlock Value;
    }

    private readonly List<ZoneUi> _zoneUis = new();

    private sealed class CatUi
    {
        public EventCategory Category;
        public required Slider Gain;
        public required TextBlock Value;
    }

    private readonly List<CatUi> _catUis = new();

    private static readonly string[] ZoneNames =
    {
        "Chest L", "Chest R", "Side L", "Side R", "Back L", "Back R"
    };

    public TuneView()
    {
        InitializeComponent();
        BuildZoneGrid();
        BuildCategoryGrid();
        MasterGain.ValueChanged += (_, _) => ApplyGlobal();
        Gamma.ValueChanged += (_, _) => ApplyGlobal();
        Threshold.ValueChanged += (_, _) => ApplyGlobal();
        ProfileCombo.SelectionChanged += (_, _) => ApplySelectedProfile();
    }

    public void OnShown()
    {
        ProfileCombo.ItemsSource = new List<string> { "Default" }
            .Concat(AppServices.Instance.Profiles.LoadAll().Select(p => p.Name))
            .Distinct()
            .ToList();
        ProfileCombo.SelectedItem = AppServices.Instance.CurrentProfile.Name;
    }

    private void ApplySelectedProfile()
    {
        if (ProfileCombo.SelectedItem is string name)
        {
            var p = AppServices.Instance.Profiles.LoadAll()
                .FirstOrDefault(x => x.Name == name);
            _p = p ?? CalibrationProfile.CreateDefault(name);
            LoadIntoUi();
        }
    }

    private void BuildZoneGrid()
    {
        // 6 zone cards: 2 rows x 3 columns.
        ZoneGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        ZoneGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int i = 0; i < 6; i++)
        {
            var zone = (Zone)i;
            var card = new Border
            {
                Classes = { "card" },
                Child = new StackPanel { Spacing = 6 }.Also(sp =>
                {
                    var header = new StackPanel { Orientation = Orientation.Horizontal };
                    header.Children.Add(new TextBlock { Text = ZoneNames[i], FontWeight = FontWeight.SemiBold });
                    var test = new Button { Content = "Test", Margin = new Avalonia.Thickness(8, 0, 0, 0), Padding = new Avalonia.Thickness(10, 2, 10, 2) };
                    test.Click += (_, _) => TestZone(zone);
                    header.Children.Add(test);
                    sp.Children.Add(header);

                    sp.Children.Add(new TextBlock { Text = "Gain", Opacity = 0.7 });
                    var gain = new Slider { Minimum = 0, Maximum = 2, Width = 240 };
                    gain.ValueChanged += (_, _) => ApplyZone(zone);
                    sp.Children.Add(gain);

                    sp.Children.Add(new TextBlock { Text = "Carrier Hz (20-200)", Opacity = 0.7 });
                    var carrier = new Slider { Minimum = 20, Maximum = 200, Width = 240 };
                    carrier.ValueChanged += (_, _) => ApplyZone(zone);
                    sp.Children.Add(carrier);

                    sp.Children.Add(new TextBlock { Text = "Pan L <-> R", Opacity = 0.7 });
                    var pan = new Slider { Minimum = 0, Maximum = 1, Width = 240 };
                    pan.ValueChanged += (_, _) => ApplyZone(zone);
                    sp.Children.Add(pan);

                    var value = new TextBlock { Opacity = 0.6, FontSize = 12 };
                    sp.Children.Add(value);

                    _zoneUis.Add(new ZoneUi { Zone = zone, Gain = gain, Carrier = carrier, Pan = pan, Value = value });
                })
            };
            Grid.SetColumn(card, i % 3);
            Grid.SetRow(card, i / 3);
            ZoneGrid.Children.Add(card);
        }
    }

    private void BuildCategoryGrid()
    {
        // 9 category cards: 3 rows x 3 columns.
        for (int r = 0; r < 3; r++)
            CategoryGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var cats = new[] { EventCategory.Gunfire, EventCategory.Impact, EventCategory.Melee, EventCategory.Magic, EventCategory.Footstep, EventCategory.Heartbeat, EventCategory.Ambience, EventCategory.UI, EventCategory.Custom };
        for (int i = 0; i < cats.Length; i++)
        {
            var cat = cats[i];
            var card = new Border
            {
                Classes = { "card" },
                Child = new StackPanel { Spacing = 6 }.Also(sp =>
                {
                    var header = new StackPanel { Orientation = Orientation.Horizontal };
                    header.Children.Add(new TextBlock { Text = cat.ToString(), FontWeight = FontWeight.SemiBold });
                    var test = new Button { Content = "Test", Margin = new Avalonia.Thickness(8, 0, 0, 0), Padding = new Avalonia.Thickness(10, 2, 10, 2) };
                    test.Click += (_, _) =>
                    {
                        var eng = AppServices.Instance.Runtime.Engine;
                        eng.Submit(new HapticEvent(Zone.FrontRight, 0.8f, 100, cat));
                        eng.Submit(new HapticEvent(Zone.BackLeft, 0.8f, 100, cat));
                    };
                    header.Children.Add(test);
                    sp.Children.Add(header);
                    var gain = new Slider { Minimum = 0, Maximum = 2, Width = 240 };
                    gain.ValueChanged += (_, _) => ApplyCategory(cat);
                    sp.Children.Add(gain);
                    var value = new TextBlock { Opacity = 0.6, FontSize = 12 };
                    sp.Children.Add(value);
                    _catUis.Add(new CatUi { Category = cat, Gain = gain, Value = value });
                })
            };
            Grid.SetColumn(card, i % 3);
            Grid.SetRow(card, i / 3);
            CategoryGrid.Children.Add(card);
        }
    }

    private void LoadIntoUi()
    {
        foreach (var ui in _zoneUis)
        {
            var z = _p.Zones[ui.Zone];
            ui.Gain.Value = z.Gain;
            ui.Carrier.Value = z.CarrierHz;
            ui.Pan.Value = z.PanLeft; // 0 = hard left, 1 = hard right
        }
        foreach (var ui in _catUis)
            ui.Gain.Value = _p.Categories[ui.Category].Gain;
        MasterGain.Value = _p.Global.MasterGain;
        Gamma.Value = _p.Global.IntensityGamma;
        Threshold.Value = _p.Global.IntensityThreshold;
    }

    private void ApplyZone(Zone zone)
    {
        var ui = _zoneUis.First(u => u.Zone == zone);
        float pan = (float)ui.Pan.Value;
        _p.Zones[zone].Gain = (float)ui.Gain.Value;
        _p.Zones[zone].CarrierHz = (float)ui.Carrier.Value;
        _p.Zones[zone].PanLeft = pan;
        _p.Zones[zone].PanRight = 1f - pan;
        var panPct = (int)MathF.Round(MathF.Abs(pan - 0.5f) * 200f);
        ui.Value.Text = $"gain {ui.Gain.Value:0.00}  {ui.Carrier.Value:0} Hz  pan {(pan < 0.5 ? "L" : "R")}{panPct}";
        AppServices.Instance.UpdateProfile(_p);
    }

    private void ApplyCategory(EventCategory cat)
    {
        var ui = _catUis.First(u => u.Category == cat);
        _p.Categories[cat].Gain = (float)ui.Gain.Value;
        ui.Value.Text = $"gain {ui.Gain.Value:0.00}";
        AppServices.Instance.UpdateProfile(_p);
    }

    private void ApplyGlobal()
    {
        _p.Global.MasterGain = (float)MasterGain.Value;
        _p.Global.IntensityGamma = (float)Gamma.Value;
        _p.Global.IntensityThreshold = (float)Threshold.Value;
        AppServices.Instance.UpdateProfile(_p);
    }

    private void TestZone(Zone zone)
        => AppServices.Instance.Runtime.Engine.Submit(new HapticEvent(zone, 0.9f, 150, EventCategory.Melee));

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        AppServices.Instance.UpdateProfile(_p);
        AppServices.Instance.SaveCurrentProfile();
    }

    private void OnReset(object? sender, RoutedEventArgs e)
    {
        _p = CalibrationProfile.CreateDefault("Default");
        LoadIntoUi();
        AppServices.Instance.UpdateProfile(_p);
    }

}
