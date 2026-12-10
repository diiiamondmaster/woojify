namespace Woojify.Core.Util;

public enum LogLevel { Debug, Info, Warn, Error }

/// <summary>Minimal thread-safe logger: ring buffer for the UI + optional file sink.</summary>
public static class Log
{
    private static readonly object Lock = new();
    private static readonly Queue<(DateTime, LogLevel, string)> Ring = new();
    private const int Capacity = 600;
    private static string? _filePath;

    public static event Action<LogLevel, string>? LineAdded;

    public static void SetFile(string path) { _filePath = path; }

    public static void Debug(string msg) => Write(LogLevel.Debug, msg);
    public static void Info(string msg) => Write(LogLevel.Info, msg);
    public static void Warn(string msg) => Write(LogLevel.Warn, msg);
    public static void Error(string msg) => Write(LogLevel.Error, msg);

    private static void Write(LogLevel level, string msg)
    {
        var line = $"[{DateTime.Now:HH:mm:ss.fff}] [{level,-5}] {msg}";
        lock (Lock)
        {
            Ring.Enqueue((DateTime.Now, level, msg));
            while (Ring.Count > Capacity) Ring.Dequeue();
            if (_filePath != null)
            {
                try { File.AppendAllText(_filePath, line + Environment.NewLine); } catch { }
            }
        }
        LineAdded?.Invoke(level, msg);
    }

    public static List<string> Tail(int count)
    {
        lock (Lock)
        {
            return Ring.TakeLast(count).Select(e => $"[{e.Item1:HH:mm:ss.fff}] [{e.Item2,-5}] {e.Item3}").ToList();
        }
    }
}

/// <summary>Minimal semantic version handling for the updater.</summary>
public readonly struct SemVer : IComparable<SemVer>
{
    public int Major { get; }
    public int Minor { get; }
    public int Patch { get; }
    public string Raw { get; }

    public SemVer(int major, int minor, int patch, string raw = "")
    {
        Major = major; Minor = minor; Patch = patch; Raw = raw;
    }

    public static SemVer? Parse(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Trim().TrimStart('v', 'V');
        var core = t.Split('-', '+')[0];
        var parts = core.Split('.');
        if (parts.Length is < 1 or > 4) return null;
        var nums = new int[4];
        for (int i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], out nums[i])) return null;
            if (nums[i] < 0) return null;
        }
        return new SemVer(nums[0], nums.Length > 1 ? nums[1] : 0, nums.Length > 2 ? nums[2] : 0, s);
    }

    public int CompareTo(SemVer other)
    {
        int c = Major.CompareTo(other.Major); if (c != 0) return c;
        c = Minor.CompareTo(other.Minor); if (c != 0) return c;
        return Patch.CompareTo(other.Patch);
    }

    public override string ToString() => $"v{Major}.{Minor}.{Patch}";
}
