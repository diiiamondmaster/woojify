using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Woojify.App.Services;

namespace Woojify.App;

public class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            AppServices.Instance.Initialize();
            desktop.MainWindow = new MainWindow();
            desktop.Exit += (_, _) => AppServices.Instance.Shutdown();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
