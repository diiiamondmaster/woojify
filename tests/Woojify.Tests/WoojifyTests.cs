using System.Text;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text.Json;
using Woojify.Core.Audio;
using Woojify.Core.AudioFallback;
using Woojify.Core.Games;
using Woojify.Core.Haptics;
using Woojify.Core.Osc;
using Woojify.Core.Protocol;
using Woojify.Core.Runtime;
using Woojify.Core.Update;
using Woojify.Core.Util;
using Xunit;

namespace Woojify.Tests;

/// <summary>The full self-test suite, identical to what the app's Diagnostics
/// page and the Windows CI run.</summary>
public class SelfTestSuite
{
    [Fact]
    public void All_SelfTests_Pass()
    {
        var results = Woojify.Core.Diagnostics.SelfTest.RunAll();
        var failed = results.Where(r => !r.Pass).ToList();
        Assert.True(failed.Count == 0,
            "Failed self-tests:\n" + string.Join("\n", failed.Select(f => $"- {f.Name}: {f.Detail}")));
        Assert.True(results.Count >= 13, $"expected >= 13 tests, ran {results.Count}");
    }
}

public class SynthTests
{
    [Fact]
    public void Six_Zones_Map_To_Opposite_Channels()
    {
        foreach (var (zone, dominant) in new[]
                 {
                     (Zone.FrontLeft, 0), (Zone.BackLeft, 0),
                     (Zone.FrontRight, 1), (Zone.BackRight, 1),
                 })
        {
            var engine = new HapticEngine();
            engine.SetSampleRate(48000);
            var buf = new float[4800 * 2];
            engine.Submit(new HapticEvent(zone, 1f, 120, EventCategory.Impact));
            engine.Render(buf, 4800);
            float eL = 0, eR = 0;
            for (int i = 0; i < buf.Length; i += 2) { eL += buf[i] * buf[i]; eR += buf[i + 1] * buf[i + 1]; }
            if (dominant == 0) Assert.True(eL > eR * 4, $"{zone}: L={eL:0.##} R={eR:0.##}");
            else Assert.True(eR > eL * 4, $"{zone}: L={eL:0.##} R={eR:0.##}");
        }
    }

    [Fact]
    public void Silent_Engine_Produces_Silence()
    {
        var engine = new HapticEngine();
        var buf = new float[480 * 2];
        engine.Render(buf, 480);
        Assert.All(buf, s => Assert.True(MathF.Abs(s) < 1e-4f, "expected silence"));
    }

    [Fact]
    public void Dc_Offset_Stays_Tiny()
    {
        var engine = new HapticEngine();
        var buf = new float[48000 * 2];
        foreach (var z in Enum.GetValues<Zone>())
            engine.Submit(new HapticEvent(z, 1f, 500, EventCategory.Ambience));
        engine.Render(buf, 48000);
        float dcL = 0, dcR = 0;
        for (int i = 0; i < buf.Length; i += 2) { dcL += buf[i]; dcR += buf[i + 1]; }
        Assert.True(MathF.Abs(dcL) / 48000f < 0.02f, $"L dc {MathF.Abs(dcL) / 48000f:0.###}");
        Assert.True(MathF.Abs(dcR) / 48000f < 0.02f, $"R dc {MathF.Abs(dcR) / 48000f:0.###}");
    }

    [Fact]
    public void ZoneLevels_Reflect_Activity()
    {
        var engine = new HapticEngine();
        var buf = new float[480 * 2];
        engine.Submit(new HapticEvent(Zone.SideRight, 1f, 200, EventCategory.Melee));
        engine.Render(buf, 480);
        Assert.True(engine.ZoneLevels[(int)Zone.SideRight] > 0.1f, "SideRight level should be hot");
        Assert.True(engine.ZoneLevels[(int)Zone.FrontLeft] < 0.05f, "FrontLeft should be cold");
    }
}

public class ProtocolTests
{
    [Fact]
    public void X40_Front_Grid_Folds_To_Chest_Plus_Sides()
    {
        // col 0 (far left) -> FrontLeft + SideLeft crosstalk
        var r = BhapticsProtocol.MapMotorToZones("VestFront", 0, 1f);
        Assert.Contains(r, x => x.zone == Zone.FrontLeft && x.intensity == 1f);
        Assert.Contains(r, x => x.zone == Zone.SideLeft && x.intensity > 0.2f);
        // col 2 (inner right) -> FrontRight only
        var r2 = BhapticsProtocol.MapMotorToZones("VestFront", 2, 1f);
        Assert.Contains(r2, x => x.zone == Zone.FrontRight && x.intensity == 1f);
    }

    [Fact]
    public void X40_Back_Grid_Outer_Cols_Hit_Sides()
    {
        var r = BhapticsProtocol.MapMotorToZones("VestBack", 3, 1f); // col 3 = far right back
        Assert.Contains(r, x => x.zone == Zone.BackRight);
        Assert.Contains(r, x => x.zone == Zone.SideRight);
    }

    [Fact]
    public void Head_And_Hands_Never_Get_Dropped()
    {
        foreach (var pos in new[] { "Head", "HandL", "GloveR", "FootL", "Arms" })
        {
            var r = BhapticsProtocol.MapMotorToZones(pos, 0, 0.8f);
            Assert.NotEmpty(r);
        }
    }

    [Fact]
    public void Intensity_Normalization()
    {
        Assert.True(MathF.Abs(BhapticsProtocol.NormalizeIntensity(100f) - 1f) < 0.001f);
        Assert.True(MathF.Abs(BhapticsProtocol.NormalizeIntensity(0.5f) - 0.5f) < 0.001f);
        Assert.True(MathF.Abs(BhapticsProtocol.NormalizeIntensity(150f) - 1f) < 0.001f);
        Assert.True(BhapticsProtocol.NormalizeIntensity(0f) == 0f);
    }

    [Fact]
    public void AppId_Is_Captured()
    {
        var json = """{"Type":"AppInfo","AppID":"BladeAndSorcery","AppVersion":"1.0"}""";
        var parsed = BhapticsProtocol.Parse(json);
        Assert.Equal("BladeAndSorcery", parsed.AppId);
    }
}

public class ServerTests
{
    private static async Task SendWs(int port, string json)
    {
        using var ws = new ClientWebSocket();
        using var cts = new CancellationTokenSource(5000);
        await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), cts.Token);
        var bytes = Encoding.UTF8.GetBytes(json);
        await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, cts.Token);
        await Task.Delay(100);
    }

    [Fact]
    public async Task Server_Accepts_Concurrent_Games()
    {
        var engine = new HapticEngine();
        using var server = new BhapticsServer(engine, 25882);
        server.Start();

        var json = """{"Submit":[{"Type":"frame","Frame":{"DurationMillis":50,"DotPoints":[{"Index":5,"Intensity":100}]}}]}""";
        var t1 = SendWs(25882, json);
        var t2 = SendWs(25882, json);
        var t3 = SendWs(25882, json);
        await Task.WhenAll(t1, t2, t3);

        await WaitFor(() => engine.EventsAccepted >= 3, 4000);
        Assert.True(server.CurrentGames().Count >= 1, "connected games tracked");
    }

    [Fact]
    public async Task Server_Http_Status_Endpoint_Responds()
    {
        var engine = new HapticEngine();
        using var server = new BhapticsServer(engine, 25883);
        server.Start();

        using var http = new HttpClient();
        var body = await http.GetStringAsync("http://127.0.0.1:25883/");
        using var doc = JsonDocument.Parse(body);
        Assert.Equal("Woojify", doc.RootElement.GetProperty("app").GetString());
    }

    [Fact]
    public async Task Server_Http_Post_Is_Accepted()
    {
        var engine = new HapticEngine();
        using var server = new BhapticsServer(engine, 25884);
        server.Start();

        using var http = new HttpClient();
        var content = new StringContent(
            """{"Submit":[{"Type":"frame","Frame":{"DurationMillis":50,"DotPoints":[{"Index":0,"Intensity":90}]}}]}""",
            Encoding.UTF8, "application/json");
        var resp = await http.PostAsync("http://127.0.0.1:25884/", content);
        Assert.True(resp.IsSuccessStatusCode);
        await WaitFor(() => engine.EventsAccepted > 0, 3000);
    }

    private static async Task WaitFor(Func<bool> cond, int timeoutMs)
    {
        int waited = 0;
        while (!cond() && waited < timeoutMs) { await Task.Delay(25); waited += 25; }
        Assert.True(cond(), "condition not met before timeout");
    }
}

public class RuntimeTests
{
    [Fact]
    public async Task Full_Pipeline_Server_To_Wav()
    {
        var wavPath = Path.Combine(Path.GetTempPath(), $"woojify-rt-{Guid.NewGuid():N}.wav");
        using (var runtime = new WoojifyRuntime(bhapticsPort: 25885, oscPort: 0))
        using (var wav = new WavSink(wavPath, 48000))
        {
            runtime.Start(wav, 48000, startOsc: false);

            using var ws = new ClientWebSocket();
            await ws.ConnectAsync(new Uri("ws://127.0.0.1:25885/"), CancellationToken.None);
            var json = """{"Submit":[{"Type":"frame","Frame":{"DurationMillis":100,"DotPoints":[{"Index":0,"Intensity":100},{"Index":22,"Intensity":70}]}}]}""";
            var bytes = Encoding.UTF8.GetBytes(json);
            await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None);

            await Task.Delay(400); // let the render loop render ~400 ms of audio
            runtime.Stop();
        }

        using var reader = new WavReader(wavPath);
        try
        {
            var rmsL = reader.Rms(0, 0, reader.FrameCount);
            var rmsR = reader.Rms(1, 0, reader.FrameCount);
            Assert.True(rmsL > 0.02f, $"expected signal, rmsL={rmsL:0.####}");
            Assert.True(rmsL > rmsR, "left-heavy event set must bias left channel");
        }
        finally { try { File.Delete(wavPath); } catch { } }
    }
}

public class OscTests
{
    [Fact]
    public async Task Osc_Zone_Message_Reaches_Engine()
    {
        var engine = new HapticEngine();
        var got = new TaskCompletionSource<HapticEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        engine.EventObserved += e => got.TrySetResult(e);
        using var server = new OscServer(engine, 25901);
        server.Start();

        using var udp = new UdpClient();
        var msg = OscServer.EncodeMessage("/woojify/zone/BackRight", 0.9f, 150);
        await udp.SendAsync(msg, msg.Length, new IPEndPoint(IPAddress.Loopback, 25901));

        var winner = await Task.WhenAny(got.Task, Task.Delay(3000));
        Assert.Same(got.Task, winner);
        var evt = await got.Task;
        Assert.Equal(Zone.BackRight, evt.Zone);
        Assert.True(MathF.Abs(evt.Intensity - 0.9f) < 0.01f);
    }

    [Fact]
    public void Osc_Encoder_Round_Trip()
    {
        var msg = OscServer.EncodeMessage("/woojify/zone/FrontLeft", 0.5f, 80);
        Assert.StartsWith("/woojify/zone/FrontLeft", Encoding.UTF8.GetString(msg));
        Assert.True(msg.Length % 4 == 0, "OSC strings must be 4-byte padded");
    }
}

public class AudioAnalyzerTests
{
    [Fact]
    public void Bass_Transient_Produces_Impact_Event()
    {
        var engine = new HapticEngine();
        var analyzer = new AudioAnalyzer(engine, 48000) { Sensitivity = 1.5f };

        // 300 ms of loud 50 Hz bass, then quiet.
        var block = new float[48000 * 2];
        for (int i = 0; i < 48000; i++)
        {
            float v = i < 14400 ? MathF.Sin(2 * MathF.PI * 50 * i / 48000f) * 0.9f : 0f;
            block[i * 2] = v;
            block[i * 2 + 1] = v * 0.8f;
        }
        analyzer.Feed(block, 48000);
        Assert.True(analyzer.EventsEmitted > 0, "expected at least one onset event");
        Assert.True(engine.EventsAccepted > 0, "engine accepted analyzer events");
    }

    [Fact]
    public void Quiet_Stream_Produces_Nothing()
    {
        var engine = new HapticEngine();
        var analyzer = new AudioAnalyzer(engine, 48000);
        var block = new float[48000 * 2];
        analyzer.Feed(block, 48000);
        Assert.True(analyzer.EventsEmitted == 0, "silence must not trigger events");
    }
}

public class UpdaterTests
{
    private sealed class FakeGithub : HttpMessageHandler
    {
        private readonly string _body;
        public FakeGithub(string body) => _body = body;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken ct)
        {
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(_body, Encoding.UTF8, "application/json"),
            });
        }
    }

    [Fact]
    public async Task FetchLatestRelease_Parses_Assets()
    {
        const string body = """
            [{"tag_name":"v1.2.0","name":"Woojify v1.2.0","draft":false,"prerelease":false,
              "body":"### Changelog\r\n- better thumps","published_at":"2026-12-01T00:00:00Z",
              "assets":[{"name":"woojify-v1.2.0-win-x64.zip","browser_download_url":"https://example.com/woojify.zip","size":1234}]}]
            """;
        var updater = new GitHubUpdater("diiiamondmaster", "woojify", new HttpClient(new FakeGithub(body)));
        var release = await updater.FetchLatestReleaseAsync();
        Assert.NotNull(release);
        Assert.Equal("v1.2.0", release!.Tag);
        Assert.Single(release.Assets);
        Assert.Equal("woojify-v1.2.0-win-x64.zip", release.Assets[0].Name);
    }

    [Fact]
    public async Task Empty_Release_List_Is_Handled()
    {
        var updater = new GitHubUpdater("diiiamondmaster", "woojify", new HttpClient(new FakeGithub("[]")));
        var release = await updater.FetchLatestReleaseAsync();
        Assert.Null(release);
    }

    [Fact]
    public void StageUpdate_Flattens_And_Writes_Script()
    {
        var dir = CreateTempAppDir();
        try
        {
            var zipPath = Path.Combine(dir, "update.zip");
            // Build a zip containing a top-level "Woojify/" folder with an exe placeholder.
            var src = Path.Combine(dir, "src", "Woojify");
            Directory.CreateDirectory(src);
            File.WriteAllText(Path.Combine(src, "Woojify.exe"), "MZ fake");
            File.WriteAllText(Path.Combine(src, "runme.txt"), "hello");
            System.IO.Compression.ZipFile.CreateFromDirectory(Path.Combine(dir, "src"), zipPath);

            var appDir = Path.Combine(dir, "Woojify-current");
            Directory.CreateDirectory(appDir);

            var result = GitHubUpdater.StageUpdate(zipPath, appDir, "1.2.0");
            Assert.True(result.Success, result.Message);
            Assert.True(File.Exists(Path.Combine(result.StagedFolder, "Woojify.exe")),
                "zip must be flattened so exe sits at staged root");
            Assert.True(File.Exists(result.ApplyScriptPath), "apply script must exist");
            var script = File.ReadAllText(result.ApplyScriptPath);
            Assert.Contains("Move-Item", script);
            Assert.True(script.Contains("\r\n"), "script must use CRLF line endings");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private static string CreateTempAppDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "woojify-stagetest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }
}

public class SemVerTests
{
    [Theory]
    [InlineData("v1.0.0", "1.0.0", 0)]
    [InlineData("v1.1.0", "1.0.0", 1)]
    [InlineData("v1.0.0", "v1.0.1", -1)]
    [InlineData("2", "1.9.9", 1)]
    [InlineData("v10.0.0", "9.9.9", 1)]
    public void Compare_Works(string a, string b, int expectedSign)
    {
        var va = SemVer.Parse(a)!.Value;
        var vb = SemVer.Parse(b)!.Value;
        int cmp = va.CompareTo(vb);
        Assert.True(Math.Sign(cmp) == expectedSign, $"{a} vs {b} gave {cmp}");
    }

    [Fact]
    public void Garbage_Is_Null()
    {
        Assert.Null(SemVer.Parse("hello"));
        Assert.Null(SemVer.Parse(""));
        Assert.NotNull(SemVer.Parse("1.0.0-beta.2")); // suffix tolerated
    }
}

public class CatalogTests
{
    [Fact]
    public void Fifteen_Target_Games_Are_Present()
    {
        Assert.True(GameCatalog.All.Count >= 15, $"catalog has {GameCatalog.All.Count} games");
    }

    [Fact]
    public void Every_Game_Has_A_Matcher()
    {
        Assert.All(GameCatalog.All, g => Assert.True(g.NameMatchers.Length > 0, $"{g.Title} has no matcher"));
    }

    [Fact]
    public void Community_Mods_Urls_Are_Https()
    {
        Assert.All(GameCatalog.All.Where(g => g.Mod != null),
            g => Assert.StartsWith("https://", g.Mod!.Url));
    }
}
