using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Woojify.App.Services;

namespace Woojify.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Nothing may crash silently. Every unhandled error lands in
        // crash.txt and, whenever possible, shows a visible dialog.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Fatal(e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject.ToString()));
        TaskScheduler.UnobservedTaskException += (_, e) =>
            LogCrash(e.Exception, silent: true);

        if (args.Contains("--console", StringComparer.OrdinalIgnoreCase))
            TryAttachConsole();

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            Fatal(ex);
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    /// <summary>Record the failure and tell the user about it (never a
    /// silent, invisible exit).</summary>
    private static void Fatal(Exception ex)
    {
        var crashPath = LogCrash(ex, silent: false);
        if (OperatingSystem.IsWindows())
        {
            try
            {
                MessageBoxW(nint.Zero,
                    "Woojify hit a fatal error and must close.\n\n" +
                    "A full report was saved to:\n" + crashPath +
                    "\n\nPlease include that file if you report this.\n" +
                    ex.Message,
                    "Woojify - fatal error", 0x10u);
            }
            catch { }
        }
        Environment.Exit(1);
    }

    private static string LogCrash(Exception ex, bool silent)
    {
        var path = "crash.txt";
        try
        {
            path = Path.Combine(AppSettings.DataFolder, "crash.txt");
            Directory.CreateDirectory(AppSettings.DataFolder);
            File.AppendAllText(path,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] Woojify {AppServices.AppVersion}\n" +
                $"silent={silent}\n{ex}\n\n");
        }
        catch { }
        return path;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(nint hWnd, string text, string caption, uint type);

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int dwProcessId);

    private const int AttachParentProcess = -1;

    private static void TryAttachConsole()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            AttachConsole(AttachParentProcess);
            System.Console.WriteLine("--- Woojify console attached; log follows ---");
            Core.Util.Log.LineAdded += (level, msg) =>
            {
                try { System.Console.WriteLine($"[{level,-5}] {msg}"); } catch { }
            };
        }
        catch { }
    }
}
