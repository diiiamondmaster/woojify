using System.Net;
using System.Net.WebSockets;
using System.Text;
using Woojify.Core.Haptics;
using Woojify.Core.Util;

namespace Woojify.Core.Protocol;

/// <summary>Describes a currently connected "game" (bHaptics SDK client).</summary>
public sealed class ConnectedGame
{
    public string Id { get; set; } = "";
    public string AppName { get; set; } = "";
    public DateTime ConnectedAt { get; set; }
    public DateTime LastSeen { get; set; }
    public long MessagesReceived { get; set; }
}

/// <summary>Stand-in for the bHaptics Player on the well-known local port
/// (default 15881). Games and community mods connecting to the player
/// WebSocket/HTTP endpoint instead land here, and their haptic data is
/// forwarded to our engine. Also exposes stats for the UI.</summary>
public sealed class BhapticsServer : IDisposable
{
    public const int DefaultPort = 15881;

    private readonly HapticEngine _engine;
    private HttpListener? _listener;
    private Thread? _acceptThread;
    private volatile bool _running;
    private readonly object _gamesLock = new();
    private readonly Dictionary<string, ConnectedGame> _games = new();

    public int Port { get; }
    public bool IsRunning => _running;
    public long TotalMessages => Interlocked.Read(ref _totalMessagesField);
    public long TotalEvents => Interlocked.Read(ref _totalEventsField);
    public long ParseFailures => Interlocked.Read(ref _parseFailuresField);

    /// <summary>Fires with a short human summary per handled message (UI event log).</summary>
    public event Action<string, string>? MessageLogged;
    /// <summary>Fires when a client connects / identifies itself.</summary>
    public event Action<ConnectedGame>? GameConnected;

    public BhapticsServer(HapticEngine engine, int port = DefaultPort)
    {
        _engine = engine;
        Port = port;
    }

    public void Start()
    {
        if (_running) return;
        _listener = new HttpListener();
        // Accept both hostnames: SDKs differ in what they dial.
        _listener.Prefixes.Add($"http://localhost:{Port}/");
        _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
        try
        {
            _listener.Start();
        }
        catch (Exception ex)
        {
            Log.Error($"BhapticsServer: cannot listen on port {Port}: {ex.Message}");
            throw;
        }
        _running = true;
        _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "woojify-bhaptics-accept" };
        _acceptThread.Start();
        Log.Info($"BhapticsServer: listening on ws://localhost:{Port}/ (bHaptics Player stand-in)");
    }

    public void Stop()
    {
        _running = false;
        try { _listener?.Stop(); } catch { }
        try { _listener?.Close(); } catch { }
        _listener = null;
    }

    public void Dispose() => Stop();

    private void AcceptLoop()
    {
        while (_running)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = _listener!.GetContext();
            }
            catch (Exception)
            {
                if (!_running) break;
                continue;
            }

            _ = Task.Run(() => HandleContext(ctx));
        }
    }

    private void HandleContext(HttpListenerContext ctx)
    {
        try
        {
            var req = ctx.Request;
            var res = ctx.Response;

            if (req.IsWebSocketRequest)
            {
                HandleWebSocket(ctx).ContinueWith(_ => { try { res.Close(); } catch { } });
                return;
            }

            switch (req.HttpMethod)
            {
                case "GET":
                    // Status endpoint, mirrors the player's "am I alive" behavior.
                    WriteJson(res, $$"""
                        {"app":"Woojify","status":"running","role":"bhaptics-player-standin","port":{{Port}},"connectedGames":{{CurrentGames().Count}}}
                        """);
                    break;
                case "POST":
                    using (var reader = new StreamReader(req.InputStream, Encoding.UTF8))
                    {
                        var body = reader.ReadToEnd();
                        var parsed = BhapticsProtocol.Parse(body);
                        if (parsed.Events.Count > 0) Dispatch(parsed, body);
                    }
                    WriteJson(res, """{"ok":true}""");
                    break;
                default:
                    res.StatusCode = 405;
                    res.Close();
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"BhapticsServer: context error: {ex.Message}");
        }
    }

    private async Task HandleWebSocket(HttpListenerContext ctx)
    {
        var remote = ctx.Request.RemoteEndPoint?.ToString() ?? "unknown";
        HttpListenerWebSocketContext wsCtx;
        try
        {
            wsCtx = await ctx.AcceptWebSocketAsync(null);
        }
        catch
        {
            return;
        }
        var ws = wsCtx.WebSocket;
        var gameId = remote;
        Log.Info($"BhapticsServer: game connected from {remote}");
        GameConnected?.Invoke(TouchGame(gameId, remote));

        var buffer = new byte[64 * 1024];
        try
        {
            while (_running && ws.State == WebSocketState.Open)
            {
                using var ms = new MemoryStream();
                WebSocketReceiveResult result;
                do
                {
                    result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
                        return;
                    }
                    ms.Write(buffer, 0, result.Count);
                } while (!result.EndOfMessage);

                var message = Encoding.UTF8.GetString(ms.ToArray());
                Interlocked.Increment(ref _totalMessagesField);
                if (message.Length == 0) continue;

                var parsed = BhapticsProtocol.Parse(message);
                if (!parsed.WasWellFormed) Interlocked.Increment(ref _parseFailuresField);
                if (parsed.AppId != null) gameId = parsed.AppId;
                TouchGame(gameId, remote, parsed.AppId);
                if (parsed.Events.Count > 0) Dispatch(parsed, message);
                else if (parsed.Summary.Length > 0)
                    MessageLogged?.Invoke(gameId, parsed.Summary);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"BhapticsServer: ws session ended ({ex.GetType().Name}: {ex.Message})");
        }
        finally
        {
            try { ws.Dispose(); } catch { }
            // Keep the game entry around (LastSeen-based pruning handles it)
            // so the Games page can show "this game was talking to us".
            Log.Info($"BhapticsServer: game disconnected ({gameId})");
        }
    }

    private long _totalMessagesField;
    private long _parseFailuresField;
    private long _totalEventsField;

    private void Dispatch(in ParsedMessage parsed, string raw)
    {
        foreach (var e in parsed.Events)
        {
            _engine.Submit(e);
            Interlocked.Increment(ref _totalEventsField);
        }
        MessageLogged?.Invoke(parsed.AppId ?? "game", parsed.Summary);
        if (raw.Length <= 4000)
            Log.Debug($"bhaptics <- {raw}");
        else
            Log.Debug($"bhaptics <- ({raw.Length} bytes) {parsed.Summary}");
    }

    private ConnectedGame TouchGame(string id, string remote, string? appName = null)
    {
        lock (_gamesLock)
        {
            if (!_games.TryGetValue(id, out var g))
            {
                g = new ConnectedGame
                {
                    Id = id,
                    AppName = appName ?? GuessAppName(id, remote),
                    ConnectedAt = DateTime.Now,
                };
                _games[id] = g;
                GameConnected?.Invoke(g);
            }
            g.LastSeen = DateTime.Now;
            g.MessagesReceived++;
            if (appName != null) g.AppName = appName;
            return g;
        }
    }

    private static string GuessAppName(string id, string remote)
    {
        if (!id.Contains('/') && id.Contains('.')) return remote; // raw endpoint as name
        return id;
    }

    public List<ConnectedGame> CurrentGames()
    {
        lock (_gamesLock)
        {
            // Prune stale entries (a game that went quiet for 10 minutes).
            var stale = _games.Where(kv => (DateTime.Now - kv.Value.LastSeen).TotalMinutes > 10).Select(kv => kv.Key).ToList();
            foreach (var s in stale) _games.Remove(s);
            return _games.Values.ToList();
        }
    }

    public List<string> ConnectedGameNames()
    {
        lock (_gamesLock) return _games.Values.Select(g => g.AppName).Distinct().ToList();
    }

    private static void WriteJson(HttpListenerResponse res, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        res.ContentType = "application/json";
        res.ContentLength64 = bytes.Length;
        res.OutputStream.Write(bytes, 0, bytes.Length);
        res.Close();
    }
}
