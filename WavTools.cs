using System.Buffers.Binary;
using System.Text;

namespace TR3PickupInjector;

/// <summary>Converts arbitrary PCM16 WAV input to the canonical form used by TR3's MAIN.SFX.</summary>
public static class WavTools
{
    public const int TargetRate = 22050;

    /// <summary>
    /// Returns a canonical 44-byte-header, 16-bit mono WAV. Stereo is down-mixed; the rate is converted to
    /// 22050 Hz (box filter when decimating, linear interpolation when interpolating) unless
    /// <paramref name="keepRate"/> is set. Throws for anything that is not 16-bit PCM.
    /// </summary>
    public static byte[] Normalize(byte[] input, bool keepRate, out string description)
    {
        ReadOnlySpan<byte> wav = input;
        if (wav.Length < 12 || !wav[..4].SequenceEqual("RIFF"u8) || !wav.Slice(8, 4).SequenceEqual("WAVE"u8))
            throw new InvalidDataException("Not a RIFF/WAVE file.");

        int p = 12;
        ushort tag = 0, channels = 0, bits = 0;
        uint rate = 0;
        int dataOff = -1, dataLen = 0;
        while (p + 8 <= wav.Length)
        {
            var id = wav.Slice(p, 4);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(wav[(p + 4)..]);
            int body = p + 8;
            if (id.SequenceEqual("fmt "u8) && body + 16 <= wav.Length)
            {
                tag = BinaryPrimitives.ReadUInt16LittleEndian(wav[body..]);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(wav[(body + 2)..]);
                rate = BinaryPrimitives.ReadUInt32LittleEndian(wav[(body + 4)..]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(wav[(body + 14)..]);
                // WAVE_FORMAT_EXTENSIBLE: real format tag is the first 2 bytes of the sub-format GUID.
                if (tag == 0xFFFE && size >= 26 && body + 26 <= wav.Length)
                    tag = BinaryPrimitives.ReadUInt16LittleEndian(wav[(body + 24)..]);
            }
            else if (id.SequenceEqual("data"u8))
            {
                dataOff = body;
                dataLen = (int)Math.Min(size, (uint)(wav.Length - body));
                break;
            }
            long next = (long)body + size + (size & 1);
            if (next > wav.Length) break;
            p = (int)next;
        }

        if (dataOff < 0 || rate == 0 || channels == 0)
            throw new InvalidDataException("WAV has no usable fmt/data chunks.");
        if (tag != 1 || bits != 16)
            throw new InvalidDataException($"Only 16-bit PCM WAV is supported (got tag {tag}, {bits} bit).");

        int frames = dataLen / (2 * channels);
        var mono = new float[frames];
        for (int i = 0; i < frames; i++)
        {
            int sum = 0;
            for (int c = 0; c < channels; c++)
                sum += BinaryPrimitives.ReadInt16LittleEndian(wav[(dataOff + (i * channels + c) * 2)..]);
            mono[i] = sum / (float)channels;
        }

        uint outRate = rate;
        float[] samples = mono;
        if (!keepRate && rate != TargetRate)
        {
            samples = Resample(mono, rate, TargetRate);
            outRate = TargetRate;
        }

        description = $"{channels}ch {rate}Hz -> 1ch {outRate}Hz, {samples.Length} samples ({samples.Length / (double)outRate:F2}s)";

        int bytes = samples.Length * 2;
        var result = new byte[44 + bytes];
        var r = result.AsSpan();
        "RIFF"u8.CopyTo(r);
        BinaryPrimitives.WriteUInt32LittleEndian(r[4..], (uint)(36 + bytes));
        "WAVE"u8.CopyTo(r[8..]);
        "fmt "u8.CopyTo(r[12..]);
        BinaryPrimitives.WriteUInt32LittleEndian(r[16..], 16);
        BinaryPrimitives.WriteUInt16LittleEndian(r[20..], 1);              // PCM
        BinaryPrimitives.WriteUInt16LittleEndian(r[22..], 1);              // mono
        BinaryPrimitives.WriteUInt32LittleEndian(r[24..], outRate);
        BinaryPrimitives.WriteUInt32LittleEndian(r[28..], outRate * 2);    // byte rate
        BinaryPrimitives.WriteUInt16LittleEndian(r[32..], 2);              // block align
        BinaryPrimitives.WriteUInt16LittleEndian(r[34..], 16);
        "data"u8.CopyTo(r[36..]);
        BinaryPrimitives.WriteUInt32LittleEndian(r[40..], (uint)bytes);
        for (int i = 0; i < samples.Length; i++)
        {
            int v = (int)MathF.Round(Math.Clamp(samples[i], short.MinValue, short.MaxValue));
            BinaryPrimitives.WriteInt16LittleEndian(r[(44 + i * 2)..], (short)v);
        }
        return result;
    }

    private static float[] Resample(float[] src, uint fromRate, uint toRate)
    {
        double ratio = fromRate / (double)toRate;
        int outLen = (int)Math.Floor(src.Length / ratio);
        var dst = new float[outLen];
        for (int i = 0; i < outLen; i++)
        {
            double start = i * ratio;
            if (ratio > 1.0)
            {
                // Decimation: average the source window to limit aliasing.
                int a = (int)Math.Floor(start);
                int b = Math.Min(src.Length, (int)Math.Ceiling(start + ratio));
                float acc = 0;
                for (int k = a; k < b; k++) acc += src[k];
                dst[i] = acc / Math.Max(1, b - a);
            }
            else
            {
                int a = (int)Math.Floor(start);
                int b = Math.Min(src.Length - 1, a + 1);
                float t = (float)(start - a);
                dst[i] = src[a] * (1 - t) + src[b] * t;
            }
        }
        return dst;
    }
}
