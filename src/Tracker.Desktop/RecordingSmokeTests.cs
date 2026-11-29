using System.Buffers.Binary;
using SoundFlow.Backends.MiniAudio;
using SoundFlow.Backends.MiniAudio.Enums;
using SoundFlow.Providers;

namespace Tracker.Desktop;

internal static class RecordingSmokeTests
{
    internal static void Run(string scratch, Action<bool, string> check)
    {
        // SoundFlow 1.4.2 forwards backend identifiers unchanged. The bundled
        // native miniaudio enumerates its no-device testing backend as 14.
        using var engine = new MiniAudioEngine([(MiniAudioBackend)14]);
        bool headersCorrect = true;
        bool samplesCorrect = true;
        bool seekCorrect = true;
        int[] rates = [6000, 8000, 11025, 22050, 44100];

        foreach (int channels in new[] { 1, 2 })
        foreach (int bits in new[] { 8, 16 })
        foreach (int rate in rates)
        {
            var format = new RecordingFormat(rate, bits, channels);
            float[] samples = Enumerable.Range(0, 2001 * channels).Select(i => (i % 7 - 3) / 3f).ToArray();
            string path = Path.Combine(scratch, $"recording-test-{Guid.NewGuid():N}.wav");
            try
            {
                using (var wave = new RecordingWave(path, format))
                {
                    wave.Write(samples.AsSpan(0, 1000 * channels));
                    wave.Write(samples.AsSpan(1000 * channels));
                    wave.Complete();
                    headersCorrect &= Math.Abs(wave.Duration.TotalSeconds - 2001d / rate) < 0.000001;
                }

                int dataSize = samples.Length * (bits / 8);
                byte[] raw = File.ReadAllBytes(path);
                headersCorrect &= raw.Length == 44 + dataSize + (dataSize & 1) &&
                    raw.AsSpan(0, 4).SequenceEqual("RIFF"u8) &&
                    BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(4)) == raw.Length - 8 &&
                    BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(20)) == 1 &&
                    BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(22)) == channels &&
                    BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(24)) == rate &&
                    BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(34)) == bits &&
                    BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(40)) == dataSize;

                using FileStream input = File.OpenRead(path);
                using var provider = new StreamDataProvider(engine, format.FloatFormat, input);
                var decoded = new float[20 * channels];
                samplesCorrect &= provider.Length == samples.Length && provider.ReadBytes(decoded) == decoded.Length;
                for (int i = 0; i < decoded.Length; i++)
                    samplesCorrect &= Math.Abs(decoded[i] - samples[i]) <= 0.01f;

                if (!provider.CanSeek)
                    seekCorrect = false;
                else
                {
                    int offset = 1100 * channels;
                    provider.Seek(offset);
                    seekCorrect &= provider.ReadBytes(decoded) == decoded.Length && Math.Abs(decoded[0] - samples[offset]) <= 0.01f;
                }
            }
            finally { File.Delete(path); }
        }

        check(headersCorrect, "Wrote correct PCM WAV headers for all 20 recording formats");
        check(samplesCorrect, "Decoded synthetic WAV samples in all 20 recording formats");
        check(seekCorrect, "Sought to a sample in all 20 recording formats");
    }
}
