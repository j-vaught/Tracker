using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using SoundFlow.Abstracts.Devices;
using SoundFlow.Backends.MiniAudio;
using SoundFlow.Components;
using SoundFlow.Enums;
using SoundFlow.Providers;
using SoundFlow.Structs;

namespace Tracker.Desktop;

internal readonly record struct RecordingFormat(int SampleRate, int Bits, int Channels)
{
    internal AudioFormat FloatFormat => new()
    {
        Format = SampleFormat.F32,
        SampleRate = SampleRate,
        Channels = Channels,
        Layout = AudioFormat.GetLayoutFromChannels(Channels)
    };
}

internal sealed record RecordingClip(string Path, RecordingFormat Format, TimeSpan Duration);

internal sealed class RecordingCapture : IDisposable
{
    private readonly string path;
    private readonly RecordingFormat format;
    private readonly RecordingWave wave;
    private readonly MiniAudioEngine engine;
    private readonly AudioCaptureDevice input;
    private bool stopped;
    private long lastSamplesAt = Stopwatch.GetTimestamp();
    private IOException? error;
    private bool reachedLimit;

    internal RecordingCapture(string path, RecordingFormat format)
    {
        this.path = path;
        this.format = format;
        wave = new RecordingWave(path, format);
        try
        {
            engine = new MiniAudioEngine();
            try
            {
                // MiniAudio falls back to a silent virtual device if no backend is available.
                if (engine.CaptureDevices.Length == 0 ||
                    engine.CaptureDevices.All(device => device.Name == "NULL Capture Device"))
                    throw new IOException("No microphone is available. Check the system input device and microphone permissions.");

                input = engine.InitializeCaptureDevice(null, format.FloatFormat);
                input.OnAudioProcessed += ReceiveSamples;
                lastSamplesAt = Stopwatch.GetTimestamp();
                input.Start();
            }
            catch
            {
                engine.Dispose();
                throw;
            }
        }
        catch
        {
            wave.Dispose();
            throw;
        }
    }

    internal TimeSpan Duration => wave.Duration;
    internal IOException? Error => Volatile.Read(ref error);
    internal bool HasTimedOut => Stopwatch.GetElapsedTime(Interlocked.Read(ref lastSamplesAt)) > TimeSpan.FromSeconds(3);
    internal bool ReachedLimit => Volatile.Read(ref reachedLimit);

    private void ReceiveSamples(Span<float> samples, Capability capability)
    {
        if (Error != null || ReachedLimit)
            return;

        Interlocked.Exchange(ref lastSamplesAt, Stopwatch.GetTimestamp());
        try
        {
            if (!wave.Write(samples))
                Volatile.Write(ref reachedLimit, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Volatile.Write(ref error, new IOException($"Could not write the recording. {ex.Message}", ex));
        }
    }

    internal RecordingClip Finish()
    {
        Stop();
        if (Error is { } failure)
            throw failure;

        TimeSpan duration = Duration;
        if (duration == TimeSpan.Zero)
            throw new IOException("No audio was received. Check the system input device and microphone permissions.");

        wave.Complete();
        return new RecordingClip(path, format, duration);
    }

    private void Stop()
    {
        if (stopped)
            return;

        stopped = true;
        try
        {
            input.Stop();
        }
        finally
        {
            input.OnAudioProcessed -= ReceiveSamples;
            engine.Dispose();
        }
    }

    public void Dispose()
    {
        try { Stop(); }
        finally { wave.Dispose(); }
    }
}

internal sealed class RecordingWave : IDisposable
{
    private const int HeaderSize = 44;
    private readonly FileStream stream;
    private readonly RecordingFormat format;
    private long samplesWritten;

    internal RecordingWave(string path, RecordingFormat format)
    {
        this.format = format;
        stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        // Reserve the PCM header. Fill the final byte counts after the device stops.
        stream.Position = HeaderSize;
    }

    internal TimeSpan Duration => TimeSpan.FromSeconds(
        (double)Interlocked.Read(ref samplesWritten) / (format.SampleRate * format.Channels));

    internal bool Write(ReadOnlySpan<float> samples)
    {
        int bytesPerSample = format.Bits / 8;
        long totalSamples = samplesWritten + samples.Length;
        // The RIFF header uses unsigned 32-bit lengths. The preview decoder indexes samples with a signed int.
        if (totalSamples > int.MaxValue || totalSamples * bytesPerSample > uint.MaxValue - HeaderSize)
            return false;

        byte[] rented = ArrayPool<byte>.Shared.Rent(checked(samples.Length * bytesPerSample));
        try
        {
            Span<byte> pcm = rented.AsSpan(0, samples.Length * bytesPerSample);
            if (format.Bits == 8)
            {
                for (int i = 0; i < samples.Length; i++)
                    pcm[i] = (byte)Math.Min(255, (Math.Clamp(samples[i], -1, 1) + 1) * 128);
            }
            else
            {
                for (int i = 0; i < samples.Length; i++)
                {
                    short sample = (short)Math.Min(short.MaxValue, Math.Clamp(samples[i], -1, 1) * 32768);
                    BinaryPrimitives.WriteInt16LittleEndian(pcm.Slice(i * sizeof(short), sizeof(short)), sample);
                }
            }

            stream.Write(pcm);
            Interlocked.Exchange(ref samplesWritten, totalSamples);
            return true;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    internal void Complete()
    {
        uint dataSize = checked((uint)(samplesWritten * (format.Bits / 8)));
        uint padding = dataSize & 1;
        if (padding != 0)
            stream.WriteByte(0);

        stream.Position = 0;
        using var writer = new BinaryWriter(stream, System.Text.Encoding.ASCII, leaveOpen: true);
        writer.Write("RIFF"u8);
        writer.Write(HeaderSize - 8 + dataSize + padding);
        writer.Write("WAVEfmt "u8);
        writer.Write(16u);
        writer.Write((ushort)1); // PCM
        writer.Write((ushort)format.Channels);
        writer.Write(format.SampleRate);
        int blockSize = format.Channels * (format.Bits / 8);
        writer.Write(format.SampleRate * blockSize);
        writer.Write((ushort)blockSize);
        writer.Write((ushort)format.Bits);
        writer.Write("data"u8);
        writer.Write(dataSize);
        stream.Flush();
    }

    public void Dispose() => stream.Dispose();
}

internal sealed class RecordingPreview : IDisposable
{
    private readonly MiniAudioEngine engine;
    private readonly AudioPlaybackDevice output;
    private readonly SoundPlayer player;
    private long lastProgressAt = Stopwatch.GetTimestamp();
    private float lastPosition;

    internal RecordingPreview(RecordingClip clip, TimeSpan start)
    {
        // Keep the clip's frame numbering through the decoder. MiniAudio converts to
        // the hardware output format when the device does not support the WAV format.
        AudioFormat format = clip.Format.FloatFormat;
        engine = new MiniAudioEngine();
        try
        {
            if (engine.PlaybackDevices.Length == 0 ||
                engine.PlaybackDevices.All(device => device.Name == "NULL Playback Device"))
                throw new IOException("No audio output device is available.");

            output = engine.InitializePlaybackDevice(null, format);
            var stream = File.OpenRead(clip.Path);
            try
            {
                var provider = new StreamDataProvider(engine, format, stream);
                try { player = new SoundPlayer(engine, format, provider); }
                catch { provider.Dispose(); throw; }
            }
            catch
            {
                stream.Dispose();
                throw;
            }

            try
            {
                if (!player.Seek(start))
                    throw new IOException("Could not open the selected playback position.");

                lastPosition = player.Time;
                output.MasterMixer.AddComponent(player);
                player.Play();
                output.Start();
            }
            catch
            {
                player.Dispose();
                throw;
            }
        }
        catch
        {
            engine.Dispose();
            throw;
        }
    }

    internal TimeSpan Position => TimeSpan.FromSeconds(player.Time);
    internal bool IsPlaying => player.State == PlaybackState.Playing;
    internal bool HasTimedOut
    {
        get
        {
            float position = player.Time;
            if (position != lastPosition)
            {
                lastPosition = position;
                lastProgressAt = Stopwatch.GetTimestamp();
            }

            return Stopwatch.GetElapsedTime(lastProgressAt) > TimeSpan.FromSeconds(3);
        }
    }

    public void Dispose()
    {
        try
        {
            output.Stop();
            output.MasterMixer.RemoveComponent(player);
        }
        finally
        {
            try { player.Dispose(); }
            finally { engine.Dispose(); }
        }
    }
}
