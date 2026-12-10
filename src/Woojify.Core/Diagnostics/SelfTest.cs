using System.Net.WebSockets;
using System.Text;
using Woojify.Core.Audio;
using Woojify.Core.Games;
using Woojify.Core.Haptics;
using Woojify.Core.Protocol;
using Woojify.Core.Runtime;
using Woojify.Core.Update;
using Woojify.Core.Util;

namespace Woojify.Core.Diagnostics;

public sealed record TestResult(string Name, bool Pass, string Detail, double Ms);

/// <summary>In-process verification suite. The exact same checks run:
///   1. on every CI build (windows + linux),
///   2. from the headless harness, and
///   3. on demand from the app's Diagnostics page.
/// If these pass, the haptic pipeline is provably alive end-to-end.</summary>
public static class SelfTest
{
    public static List<TestResult> RunAll(Action<string>? progress = null)
    {
        var results = new List<TestResult>();
        void T(string name, Action a)
        {
            progress?.Invoke(name);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                a();
                results.Add(new TestResult(name, true, "ok", sw.Elapsed.TotalMilliseconds));
            }
            catch (Exception ex)
            {
                results.Add(new TestResult(name, false, ex.Message, sw.Elapsed.TotalMilliseconds));
            }
        }

        T("synth: carrier frequency + stereo separation", SynthFrequencyAndPan);
        T("synth: envelope timing", SynthEnvelopeTiming);
        T("synth: limiter ceiling", SynthLimiter);
        T("synth: intensity curve", SynthCurve);
        T("protocol: dot frames", ProtocolDotFrames);
        T("protocol: tolerant shapes + 0-100 intensity", ProtocolTolerantShapes);
        T("protocol: path points + devices", ProtocolPathAndDevices);
        T("protocol: register + replay", ProtocolRegisterReplay);
        T("server: real WebSocket round-trip", ServerRoundTrip);
        T("engine: voice stealing + telemetry", EngineVoices);
        T("profile: json round trip", ProfileRoundTrip);
        T("updater: version compare", UpdaterVersionCompare);
        T("steam: vdf + acf parsing", SteamParsing);

        return results;
    }

    private static void Assert(bool cond, string msg)
    {
        if (!cond) throw new Exception(msg);
    }

    // ---------------------------------------------------------------

    private static string RenderTempWav(Action<HapticEngine> script, int sampleRate, out WavReader reader)
    {
        var engine = new HapticEngine();
        engine.SetSampleRate(sampleRate);
        var path = Path.Combine(Path.GetTempPath(), $"woojify-selftest-{Guid.NewGuid():N}.wav");
        int frames = sampleRate; // 1 second
        var buffer = new float[frames * 2];
        script(engine);
        engine.Render(buffer, frames);
        using (var wav = new WavSink(path, sampleRate)) wav.Write(buffer, frames);
        reader = new WavReader(path);
        return path;
    }

    private static void SynthFrequencyAndPan()
    {
        var path = RenderTempWav(e => e.Submit(new HapticEvent(Zone.BackLeft, 1f, 200, EventCategory.Impact)), 48000, out var r);
        using var _ = r;
        try
        {
            var gL = r.Goertzel(0, 45f, 200, 2400);
            var gLOff = r.Goertzel(0, 90f, 200, 2400);
            var gR = r.Goertzel(1, 45f, 200, 2400);
            Assert(gL > gLOff * 3f, $"expected energy at 45Hz carrier, got {gL:0.###} vs off-freq {gLOff:0.###}");
            var rmsL = r.Rms(0, 200, 2400);
            var rmsR = r.Rms(1, 200, 2400);
            Assert(rmsL > rmsR * 2f, $"left zone must dominate left channel: L={rmsL:0.###} R={rmsR:0.###}");
        }
        finally { try { File.Delete(path); } catch { } }
    }

    private static void SynthEnvelopeTiming()
    {
        var path = RenderTempWav(e =>
        {
            e.Submit(new HapticEvent(Zone.FrontRight, 1f, 60, EventCategory.Gunfire));
        }, 48000, out var r);
        using var _ = r;
        try
        {
            var (peakR, peakFrameR) = r.Peak(1);
            Assert(peakR > 0.2f, "expected signal on right channel");
            // Find where the release tail drops below 10% of peak.
            int end = peakFrameR;
            for (int i = peakFrameR; i < r.FrameCount; i++)
            {
                if (MathF.Abs(r.Samples[i * 2 + 1]) > peakR * 0.1f) end = i;
            }
            var lengthMs = (end - 0) / 48.0;
            // attack 2 + hold 40 + release 90 = ~130 ms, allow 30-260 ms window.
            Assert(lengthMs is > 30 and < 260, $"envelope length {lengthMs:0} ms out of expected window");
        }
        finally { try { File.Delete(path); } catch { } }
    }

    private static void SynthLimiter()
    {
        var engine = new HapticEngine();
        engine.SetSampleRate(48000);
        var buffer = new float[4800 * 2];
        foreach (var z in Enum.GetValues<Zone>())
            for (int i = 0; i < 6; i++)
                engine.Submit(new HapticEvent(z, 1f, 300, EventCategory.Impact));
        engine.Render(buffer, 4800);
        float peak = 0;
        for (int i = 0; i < buffer.Length; i++) peak = MathF.Max(peak, MathF.Abs(buffer[i]));
        Assert(peak <= 1.0f + 1e-3, $"limiter failed, peak {peak:0.###}");
        Assert(peak > 0.5f, $"limiter killed the signal entirely, peak {peak:0.###}");
    }

    private static void SynthCurve()
    {
        var engine = new HapticEngine();
        var p = Woojify.Core.Haptics.CalibrationProfile.CreateDefault();
        p.Global.IntensityGamma = 2f;
        p.Global.IntensityThreshold = 0.5f;
        engine.SetProfile(p);
        Assert(engine.ShapeIntensity(0.4f) == 0f, "below threshold must be zero");
        Assert(MathF.Abs(engine.ShapeIntensity(0.75f) - 0.25f) < 0.02f, "gamma shaping wrong");
        Assert(engine.ShapeIntensity(1f) is > 0.99f and <= 1f, "full intensity must map to ~1");
    }

    private static void ProtocolDotFrames()
    {
        // VRVest-observed shape.
        var json = """
            {"Submit":{"Frame":{"DurationMillis":150,"DotPoints":[{"Index":0,"Intensity":100},{"Index":21,"Intensity":80}]}}}
            """;
        var parsed = BhapticsProtocol.Parse(json);
        Assert(parsed.WasWellFormed, "dot frame should parse");
        Assert(parsed.Events.Count == 3, $"expected 3 folded events (front col0 + side crosstalk + back), got {parsed.Events.Count}");
        Assert(parsed.Events.Any(e => e.Zone == Zone.FrontLeft && MathF.Abs(e.Intensity - 1f) < 0.01f), "motor 0 -> FrontLeft at 1.0");
        Assert(parsed.Events.Any(e => e.Zone == Zone.BackLeft && MathF.Abs(e.Intensity - 0.8f) < 0.01f), "motor 21 -> back grid");
    }

    private static void ProtocolTolerantShapes()
    {
        // Array-of-entries shape with mixed case + 0..1 intensity + weird key type.
        var json = """
            {"Submit":[{"Type":"frame","Frame":{"DurationMillis":80,"dotPoints":[{"index":3,"intensity":0.5}]}},
                       {"Type":"key","Key":"front_hit"}]}
            """;
        var parsed = BhapticsProtocol.Parse(json);
        Assert(parsed.WasWellFormed, "mixed submit should parse");
        Assert(parsed.Events.Any(e => e.Zone == Zone.FrontRight && MathF.Abs(e.Intensity - 0.5f) < 0.01f), "motor 3 -> FrontRight");
        Assert(parsed.Events.Any(e => e.Intensity > 0f && parsed.RegisteredKey == "front_hit"), "unknown key must degrade to fallback pulse, not silence");

        Assert(!BhapticsProtocol.Parse("this is not json").WasWellFormed, "garbage must not throw");
        Assert(!BhapticsProtocol.Parse("""{"Nothing":1}""").WasWellFormed, "empty op is not well-formed");
    }

    private static void ProtocolPathAndDevices()
    {
        var json = """
            {"Submit":[{"Type":"frame","Frame":{"DurationMillis":200,
              "PathPoints":[{"X":0.1,"Y":0.2,"Intensity":90},{"X":0.9,"Y":0.8,"Intensity":50}]}}]}
            """;
        var parsed = BhapticsProtocol.Parse(json);
        Assert(parsed.Events.Any(e => e.Zone is Zone.SideLeft or Zone.FrontLeft), "far-left path point maps left");
        Assert(parsed.Events.Any(e => e.Zone is Zone.SideRight or Zone.BackRight), "right-bottom path point maps right");

        var arms = BhapticsProtocol.Parse("""
            {"Submit":[{"Frame":{"DurationMillis":50,"DotPoints":[{"Index":2,"Intensity":70}],"Position":"ForearmL"}}]}
            """);
        Assert(arms.Events.Any(e => e.Zone == Zone.SideLeft), "left arm folds to left side zone");
    }

    private static void ProtocolRegisterReplay()
    {
        var json = """
            {"Register":[{"Key":"gunshot","Project":{"Timeline":[{"Tracks":[{"Effects":[
                {"Position":{"X":0.25,"Y":0.2},"StartTime":0,"EndTime":40,"Intensity":100},
                {"Position":{"X":0.75,"Y":0.8},"StartTime":60,"EndTime":140,"Intensity":80}]}]}]}}]}
            """;
        var reg = BhapticsProtocol.Parse(json);
        Assert(reg.RegisteredKey == "gunshot", "register should capture key");

        var play = BhapticsProtocol.Parse("""{"Submit":[{"Type":"key","Key":"gunshot"}]}""");
        Assert(play.Events.Count == 2, $"replay should explode into 2 zone events, got {play.Events.Count}");
        Assert(play.Events.Any(e => e.Zone == Zone.FrontLeft), "upper-left effect lands on a left zone");
        Assert(play.Events.Any(e => e.Zone == Zone.BackRight || play.Events.Any(x => x.Zone == Zone.SideRight)), "lower-right effect lands on a right zone");
    }

    private static void ServerRoundTrip()
    {
        // Start the server, connect a real WebSocket client (the same way a
        // game does), submit a frame, assert engine output. All waits are
        // synchronous so failures surface as normal exceptions, never async-void.
        var engine = new HapticEngine();
        using var server = new BhapticsServer(engine, 25881);
        server.Start();

        using var ws = new ClientWebSocket();
        ws.ConnectAsync(new Uri("ws://127.0.0.1:25881/"), CancellationToken.None).Wait(3000);
        if (ws.State != WebSocketState.Open)
            throw new Exception("WebSocket client failed to connect");
        var json = """{"Submit":[{"Type":"frame","Frame":{"DurationMillis":60,"DotPoints":[{"Index":1,"Intensity":100}]}}]}""";
        var bytes = Encoding.UTF8.GetBytes(json);
        ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None).Wait(2000);

        int waited = 0;
        while (engine.EventsAccepted == 0 && waited < 3000)
        {
            Thread.Sleep(25); waited += 25;
        }
        Assert(engine.EventsAccepted > 0, "engine received no events from the WebSocket client");
        Assert(server.TotalMessages >= 1, "server stats must count messages");
        Assert(server.ParseFailures == 0, "round-trip message must parse cleanly");
    }

    private static void EngineVoices()
    {
        var engine = new HapticEngine();
        engine.SetSampleRate(48000);
        var buffer = new float[480 * 2];
        // 200 events at once: pool is 64, must steal without throwing.
        for (int i = 0; i < 200; i++)
            engine.Submit(new HapticEvent((Zone)(i % 6), 1f, 100, EventCategory.Impact));
        engine.Render(buffer, 480);
        Assert(engine.EventsAccepted == 200, "all events accepted");
        var stats = engine.Stats;
        Assert(stats.ActiveVoices > 0, "voices active after render");
        for (int i = 0; i < 10; i++) engine.Render(buffer, 480);
    }

    private static void ProfileRoundTrip()
    {
        var p = CalibrationProfile.CreateDefault("test", "Global");
        p.Zones[Zone.BackLeft].CarrierHz = 55f;
        var clone = CalibrationProfile.FromJson(p.ToJson());
        Assert(clone != null, "profile re-parse failed");
        Assert(MathF.Abs(clone!.Zones[Zone.BackLeft].CarrierHz - 55f) < 0.01f, "zone param lost in round trip");
        var broken = CalibrationProfile.FromJson("{ not json");
        Assert(broken == null, "broken json must yield null, not throw");
        var partial = CalibrationProfile.FromJson("""{"Name":"partial","Zones":{}}""");
        Assert(partial != null && partial.Zones.Count == 6, "partial profile must self-repair to 6 zones");
    }

    private static void UpdaterVersionCompare()
    {
        Assert(GitHubUpdater.IsNewer("v1.1.0", "v1.0.0"), "1.1.0 > 1.0.0");
        Assert(GitHubUpdater.IsNewer("2.0", "v1.9.9"), "2.0 > 1.9.9");
        Assert(!GitHubUpdater.IsNewer("v1.0.0", "v1.0.0"), "equal is not newer");
        Assert(!GitHubUpdater.IsNewer(null, "v1.0.0"), "null candidate is not newer");
        Assert(!GitHubUpdater.IsNewer("garbage", "v1.0.0"), "garbage candidate is not newer");
        Assert(GitHubUpdater.IsNewer("v1.0.1", "v1.0.0"), "patch bump is newer");
    }

    private static void SteamParsing()
    {
        const string vdf = """
            "libraryfolders"
            {
                "0"             "path"          "C:\\Program Files (x86)\\Steam"
                "1"             "path"          "D:\\SteamLibrary"
            }
            """;
        var libs = SteamLocator.ParseLibraryFolders(vdf);
        Assert(libs.Count == 2, $"expected 2 libraries, got {libs.Count}");
        Assert(libs[1] == "D:\\SteamLibrary", $"escaped path wrong: {libs[1]}");

        const string acf = """
            "AppState"
            {
                "appid"         "2441700"
                "name"          "UNDERDOGS"
                "installdir"            "UNDERDOGS"
            }
            """;
        var manifest = SteamLocator.ParseAcfManifest(acf);
        Assert(manifest != null && manifest.Value.appId == 2441700, "appid parse failed");
        Assert(manifest.Value.name == "UNDERDOGS", "name parse failed");

        var game = GameCatalog.MatchSteamApp(2441700);
        Assert(game != null && game.Title == "UNDERDOGS", "catalog match by appid failed");
        var byName = GameCatalog.MatchName("vertigo 2");
        Assert(byName?.Title == "Vertigo 2", "catalog match by name failed");
    }
}
