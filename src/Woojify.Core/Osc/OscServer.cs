using System.Net;
using System.Net.Sockets;
using System.Text;
using Woojify.Core.Haptics;
using Woojify.Core.Util;

namespace Woojify.Core.Osc;

/// <summary>Minimal OSC 1.0 UDP server. Accepts messages shaped like:
/// /woojify/zone/{FrontLeft|...} [intensity 0..1] [durationMs]
/// /woojify/test  - fires a demo pattern.
/// Bundles are unwrapped with a single timetag. Unknown addresses are logged
/// and ignored (never throw).</summary>
public sealed class OscServer : IDisposable
{
    public const int DefaultPort = 9000;

    private readonly HapticEngine _engine;
    private UdpClient? _udp;
    private Thread? _thread;
    private volatile bool _running;

    public int Port { get; }
    public bool IsRunning => _running;
    public long MessagesReceived { get; private set; }

    public event Action<string>? MessageLogged;

    public OscServer(HapticEngine engine, int port = 9000)
    {
        _engine = engine;
        Port = port;
    }

    public void Start()
    {
        if (_running) return;
        try
        {
            _udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, Port));
        }
        catch (Exception ex)
        {
            Log.Warn($"OscServer: cannot bind UDP {Port}: {ex.Message}");
            throw;
        }
        _running = true;
        _thread = new Thread(Loop) { IsBackground = true, Name = "woojify-osc" };
        _thread.Start();
        Log.Info($"OscServer: listening for OSC on udp/{Port}");
    }

    public void Dispose()
    {
        _running = false;
        try { _udp?.Close(); } catch { }
    }

    private void Loop()
    {
        var remote = new IPEndPoint(IPAddress.Any, 0);
        while (_running)
        {
            byte[] data;
            try { data = _udp!.Receive(ref remote); }
            catch (SocketException) { if (!_running) break; continue; }
            catch { break; }
            try { HandlePacket(data, 0); }
            catch (Exception ex) { Log.Debug($"OscServer: bad packet: {ex.Message}"); }
        }
    }

    private void HandlePacket(byte[] data, int offset)
    {
        if (data.Length < 4) return;
        // Bundle?
        if (data[0] == (byte)'#')
        {
            var header = ReadString(data, ref offset);
            if (header == "#bundle")
            {
                offset += 8; // skip timetag
                while (offset < data.Length)
                {
                    int size = ReadInt(data, ref offset);
                    int start = offset;
                    HandlePacket(data, start);
                    offset = start + size;
                }
            }
            return;
        }
        HandleMessage(data, ref offset);
    }

    private void HandleMessage(byte[] data, ref int offset)
    {
        var address = ReadString(data, ref offset);
        if (address.StartsWith(',')) return; // malformed
        var args = ReadArguments(data, ref offset);
        MessagesReceived++;

        if (address.StartsWith("/woojify/zone/", StringComparison.OrdinalIgnoreCase))
        {
            var zoneName = address["/woojify/zone/".Length..];
            if (Enum.TryParse<Zone>(zoneName, ignoreCase: true, out var zone))
            {
                float intensity = 0.8f;
                if (args.Count > 0 && args[0] is float or int) intensity = Convert.ToSingle(args[0]);
                int durMs = 120;
                if (args.Count > 1 && args[1] is int i2) durMs = i2;
                else if (args.Count > 1 && args[1] is float f2) durMs = (int)f2;
                _engine.Submit(new HapticEvent(zone, intensity, durMs, EventCategory.Custom));
                MessageLogged?.Invoke($"osc {zone} {intensity:0.00}");
            }
            return;
        }

        if (address.Equals("/woojify/test", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var z in Enum.GetValues<Zone>())
                _engine.Submit(new HapticEvent(z, 0.7f, 100, EventCategory.Custom));
            MessageLogged?.Invoke("osc test pattern");
            return;
        }

        MessageLogged?.Invoke($"osc ignored {address}");
    }

    private static string ReadString(byte[] d, ref int o)
    {
        int start = o;
        while (o < d.Length && d[o] != 0) o++;
        var s = Encoding.UTF8.GetString(d, start, o - start);
        o = (o + 4) & ~3; // pad to 4
        return s;
    }

    private static int ReadInt(byte[] d, ref int o)
    {
        int v = (d[o] << 24) | (d[o + 1] << 16) | (d[o + 2] << 8) | d[o + 3];
        o += 4;
        return v;
    }

    private static List<object> ReadArguments(byte[] d, ref int o)
    {
        var result = new List<object>();
        if (o >= d.Length || d[o] != (byte)',') return result;
        o++;
        int typesStart = o;
        while (o < d.Length && d[o] != 0) o++;
        var types = Encoding.ASCII.GetString(d, typesStart, o - typesStart);
        o = (o + 4) & ~3;

        foreach (var t in types)
        {
            switch (t)
            {
                case 'i': result.Add(ReadInt(d, ref o)); break;
                case 'f':
                    int raw = ReadInt(d, ref o);
                    result.Add(BitConverter.Int32BitsToSingle(raw));
                    break;
                case 's': result.Add(ReadString(d, ref o)); break;
                case 'T': result.Add(true); break;
                case 'F': result.Add(false); break;
                default: /* unsupported type: stop */ return result;
            }
        }
        return result;
    }

    /// <summary>Build an OSC message on the wire (used by tests and the demo tool).</summary>
    public static byte[] EncodeMessage(string address, params object[] args)
    {
        using var ms = new MemoryStream();
        void WritePadded(string s)
        {
            var b = Encoding.UTF8.GetBytes(s);
            ms.Write(b);
            ms.WriteByte(0);
            while (ms.Length % 4 != 0) ms.WriteByte(0);
        }
        WritePadded(address);
        var types = new System.Text.StringBuilder(",");
        foreach (var a in args)
        {
            if (a is int) types.Append('i');
            else if (a is float) types.Append('f');
            else if (a is string) types.Append('s');
            else types.Append('T');
        }
        WritePadded(types.ToString());
        foreach (var a in args)
        {
            switch (a)
            {
                case int i:
                    ms.WriteByte((byte)(i >> 24)); ms.WriteByte((byte)(i >> 16));
                    ms.WriteByte((byte)(i >> 8)); ms.WriteByte((byte)i);
                    break;
                case float f:
                    int bits = BitConverter.SingleToInt32Bits(f);
                    ms.WriteByte((byte)(bits >> 24)); ms.WriteByte((byte)(bits >> 16));
                    ms.WriteByte((byte)(bits >> 8)); ms.WriteByte((byte)bits);
                    break;
                case string s2:
                    WritePadded(s2);
                    break;
            }
        }
        return ms.ToArray();
    }
}
