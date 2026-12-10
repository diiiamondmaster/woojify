using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Woojify.App.Services;

namespace Woojify.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            Core.Util.Log.Error($"fatal: {ex}");
            try
            {
                System.IO.Directory.CreateDirectory(Services.AppSettings.DataFolder);
                System.IO.File.WriteAllText(
                    System.IO.Path.Combine(Services.AppSettings.DataFolder, "crash.txt"),
                    ex.ToString());
            }
            catch { }
            throw;
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
