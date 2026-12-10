using NAudio.CoreAudioApi;
using NAudio.Wave;
using Woojify.Core.Haptics;
using Woojify.Core.Util;

namespace Woojify.App.Services;

/// <summary>Bridges the engine to Windows audio via NAudio/WASAPI:
///  - renders engine output to the chosen vest audio endpoint (shared mode,
///    event-synced, configurable buffer);
///  - optionally captures loopback audio from the headphones for the
///    audio-fallback analyzer;
///  - plays raw calibration tones (pure sine into one channel).</summary>
public sealed class AudioHost : IDisposable
{
    private readonly HapticEngine _engine;
    private WasapiOut? _output;
    private WasapiLoopbackCapture? _loopback;
    private EngineSampleProvider? _provider;
    private MMDevice? _activeVestDevice;

    public string ActiveDeviceName { get; private set; } = "";
    public bool OutputActive => _output != null;
    public int SampleRate { get; private set; } = 48000;

    public AudioHost(HapticEngine engine) => _engine = engine;

    public sealed record DeviceInfo(string Id, string Name, bool IsDefault);

    public static List<DeviceInfo> ListOutputDevices()
    {
        var list = new List<DeviceInfo>();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var def = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            foreach (var d in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
                list.Add(new DeviceInfo(d.ID, d.FriendlyName, d.ID == def.ID));
        }
        catch (Exception ex)
        {
            Log.Warn($"device enum failed: {ex.Message}");
        }
        return list;
    }

    /// <summary>Start rendering engine output to the given device.</summary>
    public void StartOutput(string deviceId, int bufferMs)
    {
        StopOutput();
        try
        {
            var device = FindDevice(deviceId)
                ?? throw new InvalidOperationException("audio device not found (is the vest paired?)");

            var latency = Math.Clamp(bufferMs, 20, 200);
            _output = new WasapiOut(device, AudioClientShareMode.Shared, true, latency);
            _provider = new EngineSampleProvider(_engine);
            _output.Init(_provider);
            _output.Play();
            _activeVestDevice = device;
            SampleRate = _provider.WaveFormat.SampleRate;
            ActiveDeviceName = device.FriendlyName;
            Log.Info($"AudioHost: output -> {device.FriendlyName} ({latency} ms buffer, {_provider.WaveFormat.SampleRate} Hz)");
        }
        catch (Exception ex)
        {
            Log.Error($"AudioHost: failed to start output: {ex.Message}");
            StopOutput();
            throw;
        }
    }

    public void StopOutput()
    {
        try { _output?.Stop(); } catch { }
        try { _output?.Dispose(); } catch { }
        _output = null;
        _provider = null;
        _activeVestDevice = null;
        ActiveDeviceName = "";
    }

    /// <summary>Begin loopback capture for the audio-fallback analyzer.</summary>
    public void StartLoopback(string deviceId, Core.AudioFallback.AudioAnalyzer analyzer)
    {
        StopLoopback();
        try
        {
            var device = FindDevice(deviceId)
                ?? throw new InvalidOperationException("loopback device not found");
            _loopback = new WasapiLoopbackCapture(device);
            int rate = _loopback.WaveFormat.SampleRate;
            analyzer.SampleRate = rate;
            _loopback.DataAvailable += (s, e) =>
            {
                if (e.BytesRecorded == 0) return;
                int floats = e.BytesRecorded / 4;   // loopback capture is IEEE float
                var buf = new float[floats];
                Buffer.BlockCopy(e.Buffer, 0, buf, 0, e.BytesRecorded);
                analyzer.Feed(buf, floats / _loopback.WaveFormat.Channels);
            };
            _loopback.StartRecording();
            Log.Info($"AudioHost: loopback capture -> {device.FriendlyName} ({rate} Hz)");
        }
        catch (Exception ex)
        {
            Log.Error($"AudioHost: loopback failed: {ex.Message}");
            StopLoopback();
            throw;
        }
    }

    public void StopLoopback()
    {
        try { _loopback?.StopRecording(); } catch { }
        try { _loopback?.Dispose(); } catch { }
        _loopback = null;
    }

    private static MMDevice? FindDevice(string deviceId)
    {
        if (string.IsNullOrEmpty(deviceId)) return null;
        using var enumerator = new MMDeviceEnumerator();
        try { return enumerator.GetDevice(deviceId); }
        catch { return null; }
    }

    /// <summary>Play a raw calibration tone on one channel for ms duration.</summary>
    public void PlayCalibrationTone(float freqHz, int channel, int durationMs, float amplitude = 0.85f)
    {
        try
        {
            var device = _activeVestDevice
                ?? throw new InvalidOperationException("start the vest output first");
            var tone = new ToneSampleProvider(freqHz, channel, amplitude)
            {
                WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 2)
            };
            using var outWave = new WasapiOut(device, AudioClientShareMode.Shared, false, 60);
            outWave.Init(tone.Limit(durationMs));
            outWave.Play();
            Thread.Sleep(durationMs + 150);
        }
        catch (Exception ex)
        {
            Log.Warn($"tone failed: {ex.Message}");
        }
    }

    public void Dispose()
    {
        StopOutput();
        StopLoopback();
    }
}

/// <summary>Pumps engine output into the NAudio graph. Allocation-free in the
/// audio path (single reusable buffer per read size).</summary>
internal sealed class EngineSampleProvider : ISampleProvider
{
    private readonly HapticEngine _engine;
    private float[] _buffer = Array.Empty<float>();
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);

    public EngineSampleProvider(HapticEngine engine)
    {
        _engine = engine;
        _engine.SetSampleRate(WaveFormat.SampleRate);
    }

    public int Read(float[] buffer, int offset, int count)
    {
        if (_buffer.Length < count) _buffer = new float[count];
        // Render into our own buffer, then copy out (NAudio may hand us a
        // buffer with a nonzero offset).
        _engine.Render(_buffer, count / 2);
        Array.Copy(_buffer, 0, buffer, offset, count);
        return count;
    }
}

/// <summary>Simple sine generator for one channel (calibration tones).</summary>
internal sealed class ToneSampleProvider : ISampleProvider
{
    private readonly float _freq;
    private readonly int _channel;
    private readonly float _amp;
    private float _phase;
    public WaveFormat WaveFormat { get; set; } = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);

    public ToneSampleProvider(float freq, int channel, float amp)
    {
        _freq = freq; _channel = channel; _amp = amp;
    }

    public int Read(float[] buffer, int offset, int count)
    {
        int frames = count / 2;
        for (int i = 0; i < frames; i++)
        {
            float s = MathF.Sin(2 * MathF.PI * _freq * _phase / WaveFormat.SampleRate) * _amp;
            _phase++;
            buffer[offset + i * 2 + 0] = _channel == 0 ? s : 0f;
            buffer[offset + i * 2 + 1] = _channel == 1 ? s : 0f;
        }
        return count;
    }
}

internal static class ProviderExt
{
    /// <summary>Stop a provider after N ms (tone duration).</summary>
    public static ISampleProvider Limit(this ISampleProvider src, int ms)
    {
        int frames = (int)(src.WaveFormat.SampleRate * ms / 1000.0);
        return new TakeProvider(src, frames);
    }

    private sealed class TakeProvider : ISampleProvider
    {
        private readonly ISampleProvider _src;
        private int _framesLeft;
        public WaveFormat WaveFormat => _src.WaveFormat;

        public TakeProvider(ISampleProvider src, int frames)
        {
            _src = src; _framesLeft = frames;
        }

        public int Read(float[] buffer, int offset, int count)
        {
            int frames = count / 2;
            int take = Math.Min(frames, _framesLeft);
            if (take <= 0)
            {
                Array.Clear(buffer, offset, count);
                return count;
            }
            int read = _src.Read(buffer, offset, take * 2);
            _framesLeft -= read / 2;
            // zero-fill the remainder so playback ends in silence
            int rest = count - read;
            if (rest > 0) Array.Clear(buffer, offset + read, rest);
            return count;
        }
    }
}
