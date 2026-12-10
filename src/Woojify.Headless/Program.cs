using System.Text.Json;
using Woojify.Core.Audio;
using Woojify.Core.Haptics;
using Woojify.Core.Runtime;

namespace Woojify.Headless;

/// <summary>Woojify test harness and demo generator.
///
/// Commands:
///   selftest                 - run the full in-proc verification suite
///   demo <outdir>            - generate the audition WAV pack (what the
///                             vest receives for each effect; play them
///                             straight into the vest to judge feel)
///   simulate <scenario.json> <out.wav>
///                            - start the real server+engine, replay a
///                              scripted event timeline over a real
///                              WebSocket connection, render to WAV and
///                              numerically verify the result
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.WriteLine("usage: woojify-headless <selftest|demo|simulate> [args]");
            return 2;
        }

        try
        {
            return args[0].ToLowerInvariant() switch
            {
                "selftest" => RunSelfTest(),
                "demo" => RunDemo(args.Length > 1 ? args[1] : "audition-pack"),
                "simulate" => RunSimulate(args.Length > 2 ? args[1] : null, args.Length > 2 ? args[2] : "sim-out.wav"),
                _ => Unknown(args[0]),
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"FATAL: {ex.GetType().Name}: {ex.Message}");
            Console.Error.WriteLine(ex.StackTrace);
            return 1;
        }
    }

    private static int Unknown(string cmd)
    {
        Console.Error.WriteLine($"unknown command: {cmd}");
        return 2;
    }

    // ------------------------------------------------------------------

    private static int RunSelfTest()
    {
        Console.WriteLine("Woojify self-test suite");
        Console.WriteLine("=======================");
        var results = Core.Diagnostics.SelfTest.RunAll();
        var failed = 0;
        foreach (var r in results)
        {
            Console.WriteLine($"  [{(r.Pass ? "PASS" : "FAIL")}] {r.Name} ({r.Ms:0} ms) {r.Detail}");
            if (!r.Pass) failed++;
        }
        Console.WriteLine(failed == 0
            ? $"\nALL {results.Count} SELF-TESTS PASSED"
            : $"\n{failed} of {results.Count} SELF-TESTS FAILED");
        return failed == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------

    private static int RunDemo(string outDir)
    {
        Console.WriteLine($"Generating audition pack in {Path.GetFullPath(outDir)} ...");
        var files = Core.Audio.AuditionPack.GenerateTo(outDir,
            f => Console.WriteLine($"  wrote {f}"));
        Console.WriteLine($"\nAudition pack: {files.Count} files in {Path.GetFullPath(outDir)}");
        Console.WriteLine("Play these through the vest (BT or 3.5mm) to audition the effect set.");
        return 0;
    }

    // ------------------------------------------------------------------

    private static int RunSimulate(string? scenarioPath, string outWav)
    {
        if (scenarioPath == null || !File.Exists(scenarioPath))
        {
            Console.Error.WriteLine("scenario file not found; see docs/TESTING.md for format");
            return 2;
        }

        const int port = 25890;
        using var doc = JsonDocument.Parse(File.ReadAllText(scenarioPath));
        var root = doc.RootElement;

        int sampleRate = root.TryGetProperty("sampleRate", out var srEl) ? srEl.GetInt32() : 48000;
        var timeline = new List<(int atMs, string action, string? payload)>();
        if (root.TryGetProperty("timeline", out var tl) && tl.ValueKind == JsonValueKind.Array)
        {
            foreach (var e in tl.EnumerateArray())
            {
                int atMs = e.GetProperty("atMs").GetInt32();
                string action = e.GetProperty("action").GetString() ?? "bhaptics";
                string? payload = e.TryGetProperty("payload", out var pl) ? pl.GetRawText() : null;
                timeline.Add((atMs, action, payload));
            }
        }

        Console.WriteLine($"scenario: {timeline.Count} steps, port {port}, {sampleRate} Hz");

        using var runtime = new WoojifyRuntime(bhapticsPort: port, oscPort: 0);
        using var wav = new WavSink(outWav, sampleRate);
        runtime.Start(wav, sampleRate, startOsc: false);

        // A real game client over a real WebSocket, exactly like a game.
        using var ws = new System.Net.WebSockets.ClientWebSocket();
        ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), CancellationToken.None).Wait(4000);
        Console.WriteLine("connected as fake game");

        var sw = System.Diagnostics.Stopwatch.StartNew();
        foreach (var (atMs, action, payload) in timeline)
        {
            while (sw.ElapsedMilliseconds < atMs) Thread.Sleep(5);
            switch (action)
            {
                case "bhaptics":
                    var bytes = System.Text.Encoding.UTF8.GetBytes(payload ?? "{}");
                    ws.SendAsync(new ArraySegment<byte>(bytes),
                        System.Net.WebSockets.WebSocketMessageType.Text, true,
                        CancellationToken.None).Wait(2000);
                    Console.WriteLine($"  [{atMs,5} ms] sent bhaptics payload ({bytes.Length} bytes)");
                    break;
                case "event" when payload != null:
                    var p = JsonDocument.Parse(payload).RootElement;
                    var zone = Enum.Parse<Zone>(p.GetProperty("zone").GetString()!);
                    float inten = p.TryGetProperty("intensity", out var iv) ? iv.GetSingle() : 1f;
                    int dur = p.TryGetProperty("durationMs", out var dv) ? dv.GetInt32() : 100;
                    var cat = p.TryGetProperty("category", out var cv)
                        ? Enum.Parse<EventCategory>(cv.GetString()!)
                        : EventCategory.Custom;
                    runtime.Engine.Submit(new HapticEvent(zone, inten, dur, cat));
                    Console.WriteLine($"  [{atMs,5} ms] direct event {zone} {inten:0.0}");
                    break;
            }
        }

        Console.WriteLine("draining tail...");
        Thread.Sleep(500);
        runtime.Stop();

        // Numeric verification of the rendered WAV.
        using var reader = new WavReader(outWav);
        var rmsL = reader.Rms(0, 0, reader.FrameCount);
        var rmsR = reader.Rms(1, 0, reader.FrameCount);
        var (peak, _) = reader.Peak(0);
        Console.WriteLine();
        Console.WriteLine($"verify: frames={reader.FrameCount} ({reader.FrameCount / (double)sampleRate:0.00} s)");
        Console.WriteLine($"verify: rmsL={rmsL:0.000} rmsR={rmsR:0.000} peakL={peak:0.000}");
        bool pass = peak > 0.15f && (rmsL > 0.001f || rmsR > 0.001f);
        Console.WriteLine(pass ? "VERIFY: PASS" : "VERIFY: FAIL");
        return pass ? 0 : 1;
    }
}
