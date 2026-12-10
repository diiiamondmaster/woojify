using System.Text.Json;
using Woojify.Core.Audio;
using Woojify.Core.AudioFallback;
using Woojify.Core.Games;
using Woojify.Core.Haptics;
using Woojify.Core.Osc;
using Woojify.Core.Protocol;
using Woojify.Core.Update;
using Woojify.Core.Util;

namespace Woojify.Core.Runtime;

/// <summary>Wires the connectors to the engine and owns the audio render pump.
/// This is the shared runtime used by both the desktop app and the headless
/// test harness, which is what lets CI exercise the whole pipeline.</summary>
public sealed class WoojifyRuntime : IDisposable
{
    public HapticEngine Engine { get; } = new();
    public BhapticsServer Bhaptics { get; }
    public OscServer? Osc { get; private set; }
    public AudioAnalyzer? AudioFallback { get; private set; }

    public const string Owner = "diiiamondmaster";
    public const string Repo = "woojify";

    private Thread? _renderThread;
    private volatile bool _running;
    private IAudioSink _sink = new NullSink();

    public int SampleRate { get; private set; } = 48000;
    public bool IsRunning => _running;

    public event Action<string, string>? Activity;   // (source, message)

    public WoojifyRuntime(int bhapticsPort = BhapticsServer.DefaultPort, int oscPort = OscServer.DefaultPort)
    {
        Bhaptics = new BhapticsServer(Engine, bhapticsPort);
        if (oscPort > 0)
        {
            Osc = new OscServer(Engine, oscPort);
            Osc.MessageLogged += m => Activity?.Invoke("osc", m);
        }
        Bhaptics.MessageLogged += (who, what) => Activity?.Invoke(who, what);
        Bhaptics.GameConnected += g => Activity?.Invoke("bhaptics", $"game connected: {g.AppName}");
    }

    public void Start(IAudioSink? sink = null, int sampleRate = 48000, bool startOsc = true, bool startAudioFallback = false)
    {
        if (_running) return;
        SampleRate = sampleRate;
        Engine.SetSampleRate(sampleRate);
        _sink = sink ?? new NullSink();
        if (startAudioFallback)
            AudioFallback = new AudioAnalyzer(Engine, sampleRate);

        StartConnectors(sampleRate, startOsc);

        _running = true;
        _renderThread = new Thread(RenderLoop) { IsBackground = true, Name = "woojify-render", Priority = ThreadPriority.AboveNormal };
        _renderThread.Start();
        Log.Info($"WoojifyRuntime: started (sampleRate={sampleRate}, bhapticsPort={Bhaptics.Port})");
    }

    /// <summary>Start only the connectors (bHaptics server, OSC) without the
    /// render pump. The desktop app uses this: its WASAPI output drives
    /// Engine.Render directly from the audio callback instead of our own
    /// render thread (the device paces itself).</summary>
    public void StartConnectors(int sampleRate = 48000, bool startOsc = true, bool startAudioFallback = false)
    {
        SampleRate = sampleRate;
        Engine.SetSampleRate(sampleRate);
        if (startAudioFallback)
            AudioFallback = new AudioAnalyzer(Engine, sampleRate);

        Bhaptics.Start();
        if (startOsc && Osc != null)
        {
            try { Osc.Start(); }
            catch (Exception ex) { Log.Warn($"OSC disabled: {ex.Message}"); Osc = null; }
        }
        Log.Info($"WoojifyRuntime: connectors up (bhapticsPort={Bhaptics.Port}, osc={(Osc != null ? "on" : "off")})");
    }

    private void RenderLoop()
    {
        // 10 ms blocks: low, predictable latency; matches WASAPI shared period.
        int frames = Math.Max(1, SampleRate / 100);
        var buffer = new float[frames * HapticEngine.Channels];
        var period = TimeSpan.FromSeconds(frames / (double)SampleRate);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var nextDeadline = clock.Elapsed;
        while (_running)
        {
            Engine.Render(buffer, frames);
            try { _sink.Write(buffer, frames); }
            catch (Exception ex)
            {
                Log.Error($"RenderLoop: sink error: {ex.Message}");
                Thread.Sleep(100);
            }
            // Real-time pacing: a live audio device blocks in Write() and
            // self-paces; a file/null sink does not, so we sleep the remainder.
            nextDeadline += period;
            var ahead = nextDeadline - clock.Elapsed;
            if (ahead > TimeSpan.Zero) Thread.Sleep(ahead);
        }
    }

    /// <summary>Render exactly N ms of audio (used by harness + self-test).</summary>
    public void RenderForTest(int milliseconds, IAudioSink sink)
    {
        int frames = SampleRate / 1000 * milliseconds;
        var buffer = new float[frames * HapticEngine.Channels];
        Engine.Render(buffer, frames);
        sink.Write(buffer, frames);
    }

    /// <summary>Attach or detach the audio-fallback analyzer (the app's
    /// loopback capture feeds it; enabling alone does nothing harmful).</summary>
    public void EnableAudioFallback() => AudioFallback ??= new Core.AudioFallback.AudioAnalyzer(Engine, SampleRate);

    public void DisableAudioFallback() => AudioFallback = null;

    public void Stop()
    {
        if (!_running) return;
        _running = false;
        try { _renderThread?.Join(2000); } catch { }
        Bhaptics.Stop();
        Osc?.Dispose();
        Osc = null;
        AudioFallback = null;
        Log.Info("WoojifyRuntime: stopped");
    }

    public void Dispose() => Stop();

    // ------------------------------------------------------------------
    // Update plumbing shared by the UI and tests
    // ------------------------------------------------------------------

    public GitHubUpdater CreateUpdater(HttpClient? http = null) => new(Owner, Repo, http);
}
