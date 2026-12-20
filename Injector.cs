using System.Buffers.Binary;

namespace TR3PickupInjector;

/// <summary>Parameters of the sound-details record created for the injected sound.</summary>
public sealed record SoundParams(
    int SoundId = 62,
    byte Volume = 204,
    byte Range = 13,
    byte Chance = 0,
    byte Pitch = 0,
    ushort Characteristics = 0x0004); // mode 0, 1 sample, no randomisation

public sealed record InjectResult(byte[] NewBytes, int DetailsIndex, int SampleIndicesSlot, bool ReusedSlot, bool UpdatedInPlace);

public static class Injector
{
    /// <summary>
    /// Produces a new level image where SoundMap[SoundId] points to a SoundDetails record that plays
    /// MAIN.SFX sample <paramref name="sfxSample"/>. Only the tail of the file (SoundMap, SoundDetails,
    /// SampleIndices) is rewritten; everything before SoundMap is copied untouched.
    /// </summary>
    public static InjectResult Inject(Tr3Level level, SoundParams p, int sfxSample, bool force)
    {
        if (p.SoundId < 0 || p.SoundId >= Tr3Level.SoundMapSize)
            throw new ArgumentException($"sound id must be in 0..{Tr3Level.SoundMapSize - 1}");

        short currentDetails = level.SoundMap[p.SoundId];
        if (currentDetails >= 0 && !force)
            throw new InvalidOperationException(
                $"SoundMap[{p.SoundId}] is already mapped (details {currentDetails}). Use --force to replace it.");

        var soundMap = (short[])level.SoundMap.Clone();
        var details = level.SoundDetails.ToList();
        var indices = level.SampleIndices.ToList();

        // Reuse an existing slot when the level already references this MAIN.SFX sample.
        int slot = indices.IndexOf((uint)sfxSample);
        bool reused = slot >= 0;
        if (!reused)
        {
            slot = indices.Count;
            indices.Add((uint)sfxSample);
        }

        var record = new Tr3SoundDetails((ushort)slot, p.Volume, p.Range, p.Chance, p.Pitch, p.Characteristics);

        // With --force, overwrite the existing record in place unless another sound id shares it.
        int detailsIndex;
        bool inPlace = false;
        if (currentDetails >= 0 && soundMap.Count(d => d == currentDetails) == 1)
        {
            detailsIndex = currentDetails;
            details[detailsIndex] = record;
            inPlace = true;
        }
        else
        {
            detailsIndex = details.Count;
            details.Add(record);
        }
        soundMap[p.SoundId] = (short)detailsIndex;

        using var ms = new MemoryStream();
        ms.Write(level.Bytes, 0, level.SoundMapOffset);

        Span<byte> buf = stackalloc byte[8];
        foreach (var m in soundMap)
        {
            BinaryPrimitives.WriteInt16LittleEndian(buf, m);
            ms.Write(buf[..2]);
        }

        BinaryPrimitives.WriteUInt32LittleEndian(buf, (uint)details.Count);
        ms.Write(buf[..4]);
        foreach (var d in details)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(buf, d.Sample);
            buf[2] = d.Volume;
            buf[3] = d.Range;
            buf[4] = d.Chance;
            buf[5] = d.Pitch;
            BinaryPrimitives.WriteUInt16LittleEndian(buf[6..], d.Characteristics);
            ms.Write(buf[..8]);
        }

        BinaryPrimitives.WriteUInt32LittleEndian(buf, (uint)indices.Count);
        ms.Write(buf[..4]);
        foreach (var i in indices)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(buf, i);
            ms.Write(buf[..4]);
        }

        return new InjectResult(ms.ToArray(), detailsIndex, slot, reused, inPlace);
    }
}
