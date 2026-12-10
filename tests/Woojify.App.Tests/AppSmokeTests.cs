using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Woojify.App;
using Woojify.App.Services;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(Woojify.App.Tests.TestAppBuilder))]
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Woojify.App.Tests;

/// <summary>UI smoke tests: run the REAL app (App.axaml theme, MainWindow,
/// every page constructor, navigation, button wiring) against the headless
/// platform. If the app crashes at launch because of XAML, constructors or
/// startup services, these tests fail with the actual exception - on the
/// build server, before any human ever sees it.</summary>
internal static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = true })
            .UseSkia()
            .WithInterFont()
            .LogToTrace();
}

public class AppSmokeTests
{
    private static MainWindow? _window;
    private static AppServices? _services;

    private static MainWindow CreateWindow()
    {
        if (_window != null) return _window;
        _services = AppServices.Instance;
        _services.Initialize();   // the real startup path (connectors, settings)
        _window = new MainWindow();
        _window.Show();
        return _window;
    }

    [AvaloniaFact]
    public void App_xaml_theme_loads()
    {
        var app = Application.Current;
        Assert.NotNull(app);
        Assert.NotEmpty(app.Styles); // FluentTheme + app styles compiled in
    }

    [AvaloniaFact]
    public void Main_window_constructs_with_every_page()
    {
        var w = CreateWindow();
        Assert.Equal("Woojify - a vested interest in your immersion", w.Title);
        // All 7 pages are constructed at MainWindow creation (x:Name fields).
        Assert.NotNull(w.PageDashboard);
        Assert.NotNull(w.PageGames);
        Assert.NotNull(w.PageTune);
        Assert.NotNull(w.PageCalibrate);
        Assert.NotNull(w.PageAudio);
        Assert.NotNull(w.PageUpdates);
        Assert.NotNull(w.PageDiagnostics);
    }

    [AvaloniaFact]
    public void Navigation_switches_every_page_without_crashing()
    {
        var w = CreateWindow();
        for (int i = 0; i < 7; i++)
        {
            Dispatcher.UIThread.RunJobs();
            w.Nav.SelectedIndex = i;
            Dispatcher.UIThread.RunJobs();
        }
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void Dashboard_test_buttons_fire_real_engine_events()
    {
        var w = CreateWindow();
        Dispatcher.UIThread.RunJobs();
        long before = _services!.Runtime.Engine.EventsAccepted;
        w.PageDashboard.OnTestAll(null!, new RoutedEventArgs());
        w.PageDashboard.OnTestHeartbeat(null!, new RoutedEventArgs());
        Dispatcher.UIThread.RunJobs();
        Assert.True(_services.Runtime.Engine.EventsAccepted >= before + 8,
            $"expected >= 8 events from test buttons, got {_services.Runtime.Engine.EventsAccepted - before}");
    }

    [AvaloniaFact]
    public void Startup_services_are_alive()
    {
        CreateWindow();
        // bHaptics stand-in should be running (port free in this environment).
        Assert.True(_services!.Runtime.Bhaptics.IsRunning,
            "bHaptics stand-in server must be listening after startup");
        Assert.NotNull(_services.CurrentProfile);
        Assert.Equal(6, _services.CurrentProfile.Zones.Count);
    }
}
