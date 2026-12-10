using System.Text;

namespace Woojify.Core.Audio;

/// <summary>Anything that consumes the engine's stereo float output.</summary>
public interface IAudioSink
{
    void Write(float[] buffer, int frames);
}

/// <summary>Null sink (engine warm-up / headless benchmarks).</summary>
public sealed class NullSink : IAudioSink
{
    public void Write(float[] buffer, int frames) { }
}

/// <summary>Writes 16-bit PCM stereo WAV - used by the headless test harness,
/// CI verification and the "audition pack" demo generator.</summary>
public sealed class WavSink : IAudioSink, IDisposable
{
    private readonly FileStream _stream;
    private readonly BinaryWriter _writer;
    private long _framesWritten;

    public int SampleRate { get; }

    public WavSink(string path, int sampleRate = 48000)
    {
        SampleRate = sampleRate;
        _stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        _writer = new BinaryWriter(_stream, Encoding.UTF8, leaveOpen: false);
        // Write a placeholder header; finalize on Dispose.
        _writer.Write("RIFF"u8);
        _writer.Write(0); // size, patched later
        _writer.Write("WAVE"u8);
        _writer.Write("fmt "u8);
        _writer.Write(16);
        _writer.Write((short)1);      // PCM
        _writer.Write((short)2);      // stereo
        _writer.Write(sampleRate);
        _writer.Write(sampleRate * 4); // byte rate
        _writer.Write((short)4);      // block align
        _writer.Write((short)16);     // bits
        _writer.Write("data"u8);
        _writer.Write(0); // data size, patched later
    }

    public void Write(float[] buffer, int frames)
    {
        for (int i = 0; i < frames * 2; i++)
        {
            var s = Math.Clamp(buffer[i], -1f, 1f);
            _writer.Write((short)(s * 32767f));
        }
        _framesWritten += frames;
    }

    public void Dispose()
    {
        _writer.Flush();
        var dataBytes = _framesWritten * 4;
        _stream.Seek(4, SeekOrigin.Begin);
        _writer.Write((int)(36 + dataBytes));
        _stream.Seek(40, SeekOrigin.Begin);
        _writer.Write((int)dataBytes);
        _writer.Dispose(); // closes stream too
    }
}

/// <summary>Reads a 16-bit PCM WAV back and exposes samples for verification.</summary>
public sealed class WavReader : IDisposable
{
    public float[] Samples { get; }    // interleaved stereo
    public int SampleRate { get; }

    public WavReader(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read);
        using var br = new BinaryReader(fs);
        var riff = br.ReadBytes(4);
        if (Encoding.UTF8.GetString(riff) != "RIFF") throw new InvalidDataException("not a RIFF file");
        br.ReadInt32();
        if (Encoding.UTF8.GetString(br.ReadBytes(4)) != "WAVE") throw new InvalidDataException("not WAVE");
        short channels = 0, bits = 0;
        int dataLen = 0;
        while (fs.Position < fs.Length)
        {
            var id = Encoding.UTF8.GetString(br.ReadBytes(4));
            var len = br.ReadInt32();
            if (id == "fmt ")
            {
                br.ReadInt16(); // format
                channels = br.ReadInt16();
                SampleRate = br.ReadInt32();
                br.ReadInt32(); // byte rate
                br.ReadInt16(); // block align
                bits = br.ReadInt16();
                if (len > 16) fs.Seek(len - 16, SeekOrigin.Current);
            }
            else if (id == "data")
            {
                dataLen = len;
                break;
            }
            else
            {
                fs.Seek(len, SeekOrigin.Current);
            }
        }
        if (channels != 2 || bits != 16)
            throw new InvalidDataException($"expected 16-bit stereo, got {channels}ch/{bits}bit");
        var rawBytes = new byte[dataLen];
        int read = br.Read(rawBytes);
        int shortsRead = read / 2;
        Samples = new float[shortsRead];
        for (int i = 0; i < shortsRead; i++)
        {
            short s = (short)(rawBytes[i * 2] | (rawBytes[i * 2 + 1] << 8));
            Samples[i] = s / 32767f;
        }
    }

    public void Dispose() { }

    /// <summary>Goertzel magnitude at a frequency for one channel.</summary>
    public float Goertzel(int channel, float freqHz, int startFrame, int frameCount)
    {
        int n = frameCount;
        if (n <= 0) return 0;
        float k = 2f * MathF.PI * freqHz / SampleRate;
        float coeff = 2f * MathF.Cos(k);
        float s0 = 0, s1 = 0, s2 = 0;
        for (int i = 0; i < n; i++)
        {
            int idx = (startFrame + i) * 2 + channel;
            if (idx >= Samples.Length) break;
            s0 = Samples[idx] + coeff * s1 - s2;
            s2 = s1;
            s1 = s0;
        }
        return MathF.Sqrt(s1 * s1 + s2 * s2 - coeff * s1 * s2) / n;
    }

    public (float peak, int peakFrame) Peak(int channel, int startFrame = 0)
    {
        float peak = 0; int pf = startFrame;
        for (int i = startFrame; i * 2 + channel < Samples.Length; i++)
        {
            var a = MathF.Abs(Samples[i * 2 + channel]);
            if (a > peak) { peak = a; pf = i; }
        }
        return (peak, pf);
    }

    public float Rms(int channel, int startFrame, int frameCount)
    {
        double acc = 0; int n = 0;
        for (int i = 0; i < frameCount; i++)
        {
            int idx = (startFrame + i) * 2 + channel;
            if (idx >= Samples.Length) break;
            acc += Samples[idx] * Samples[idx];
            n++;
        }
        return n == 0 ? 0 : MathF.Sqrt((float)(acc / n));
    }

    public int FrameCount => Samples.Length / 2;
}
