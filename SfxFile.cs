using System.Buffers.Binary;
using System.Text;

namespace TR3PickupInjector;

/// <summary>
/// MAIN.SFX (TR2/TR3): plain concatenation of RIFF/WAVE files with no catalogue.
/// Level SampleIndices[] hold the sequence number of the sample inside this file (TRosettaStone 8.4).
/// </summary>
public sealed class SfxFile
{
    public readonly record struct Sample(int Index, int Offset, int Length);

    public byte[] Bytes { get; private set; }
    public List<Sample> Samples { get; } = [];

    private SfxFile(byte[] bytes)
    {
        Bytes = bytes;
        Scan();
    }

    public static SfxFile Load(string path) => new(File.ReadAllBytes(path));

    private void Scan()
    {
        int p = 0;
        while (p < Bytes.Length)
        {
            if (p + 12 > Bytes.Length
                || Encoding.ASCII.GetString(Bytes, p, 4) != "RIFF"
                || Encoding.ASCII.GetString(Bytes, p + 8, 4) != "WAVE")
                throw new InvalidDataException($"MAIN.SFX: expected a RIFF/WAVE header at offset 0x{p:X}.");

            int len = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(p + 4)) + 8);
            if (p + len > Bytes.Length)
                throw new InvalidDataException($"MAIN.SFX: sample #{Samples.Count} overruns the file.");

            Samples.Add(new Sample(Samples.Count, p, len));
            p += len;
        }
    }

    public ReadOnlySpan<byte> GetWav(int index)
    {
        var s = Samples[index];
        return Bytes.AsSpan(s.Offset, s.Length);
    }

    /// <summary>Describes a WAV blob (format, rate, duration). Returns null when it cannot be parsed.</summary>
    public static WavInfo? Describe(ReadOnlySpan<byte> wav)
    {
        if (wav.Length < 12 || !wav[..4].SequenceEqual("RIFF"u8) || !wav.Slice(8, 4).SequenceEqual("WAVE"u8))
            return null;

        int p = 12;
        ushort fmtTag = 0, channels = 0, bits = 0;
        uint rate = 0, dataLen = 0;
        bool haveFmt = false, haveData = false;
        while (p + 8 <= wav.Length)
        {
            var id = wav.Slice(p, 4);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(wav[(p + 4)..]);
            int body = p + 8;
            if (id.SequenceEqual("fmt "u8) && body + 16 <= wav.Length)
            {
                fmtTag = BinaryPrimitives.ReadUInt16LittleEndian(wav[body..]);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(wav[(body + 2)..]);
                rate = BinaryPrimitives.ReadUInt32LittleEndian(wav[(body + 4)..]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(wav[(body + 14)..]);
                haveFmt = true;
            }
            else if (id.SequenceEqual("data"u8))
            {
                dataLen = size;
                haveData = true;
            }
            long next = (long)body + size + (size & 1);
            if (next > wav.Length) break;
            p = (int)next;
        }
        if (!haveFmt || !haveData) return null;
        double seconds = rate == 0 || channels == 0 || bits == 0
            ? 0
            : dataLen / (double)(rate * channels * (bits / 8));
        return new WavInfo(fmtTag, channels, rate, bits, seconds);
    }

    /// <summary>Appends a WAV file at the end of the archive and returns its sample index.</summary>
    public int Append(byte[] wav)
    {
        int index = Samples.Count;
        int offset = Bytes.Length;
        var merged = new byte[Bytes.Length + wav.Length];
        Buffer.BlockCopy(Bytes, 0, merged, 0, Bytes.Length);
        Buffer.BlockCopy(wav, 0, merged, Bytes.Length, wav.Length);
        Bytes = merged;
        Samples.Add(new Sample(index, offset, wav.Length));
        return index;
    }

    public void Save(string path) => File.WriteAllBytes(path, Bytes);
}

public readonly record struct WavInfo(ushort FormatTag, ushort Channels, uint SampleRate, ushort Bits, double Seconds)
{
    public bool IsPcm16Mono => FormatTag == 1 && Channels == 1 && Bits == 16;
    public override string ToString() =>
        $"{(FormatTag == 1 ? "PCM" : $"fmt{FormatTag}")} {Channels}ch {SampleRate}Hz {Bits}bit {Seconds:F2}s";
}
