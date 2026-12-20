using System.Buffers.Binary;

namespace TR3PickupInjector;

/// <summary>tr_animation (32 bytes). See TRosettaStone 6.2.</summary>
public sealed class Tr3Animation
{
    public int Index;
    public uint FrameOffset;
    public byte FrameRate, FrameSize;
    public ushort StateId;
    public int Speed, Accel;
    public ushort FrameStart, FrameEnd, NextAnimation, NextFrame;
    public ushort NumStateChanges, StateChangeOffset;
    public ushort NumAnimCommands, AnimCommandOffset;
}

/// <summary>tr_model (18 bytes).</summary>
public sealed class Tr3Model
{
    public uint Id;
    public ushort NumMeshes, StartingMesh;
    public uint MeshTree, FrameOffset;
    public ushort Animation;
}

/// <summary>tr3_sound_details (8 bytes). See TRosettaStone 8.3.2.</summary>
public readonly record struct Tr3SoundDetails(
    ushort Sample, byte Volume, byte Range, byte Chance, byte Pitch, ushort Characteristics)
{
    /// <summary>Bits 0-1: 0 = normal, 1 = rewind, 2 = wait, 3 = loop (TR3).</summary>
    public int Mode => Characteristics & 3;
    /// <summary>Bits 2-7: number of samples in the group.</summary>
    public int NumSamples => (Characteristics >> 2) & 0x3F;
    public bool RandomPitch => (Characteristics & 0x2000) != 0;
    public bool RandomGain => (Characteristics & 0x4000) != 0;

    public override string ToString() =>
        $"sample={Sample} vol={Volume} range={Range} chance={Chance} pitch={Pitch} " +
        $"chars=0x{Characteristics:X4} (mode={Mode} n={NumSamples} rndPitch={RandomPitch} rndGain={RandomGain})";
}

/// <summary>A PlaySound (type 5) anim command found in the AnimCommands array.</summary>
public readonly record struct PlaySoundCommand(
    int AnimIndex, int Frame, int RawSoundArg, int WordIndex)
{
    public int SoundId => RawSoundArg & 0x3FFF;
    public bool DryOnly => (RawSoundArg & 0x4000) != 0;
    public bool WaterOnly => (RawSoundArg & 0x8000) != 0;
}

/// <summary>
/// Minimal, read-only structural parser for a Tomb Raider III PC level (.TR2, version 0xFF180038).
/// It walks the whole file to locate the animation and sound tables and validates that the walk
/// ends exactly at end-of-file. Layout reference: TRosettaStone, section 10.3.
/// </summary>
public sealed class Tr3Level
{
    public const uint ExpectedVersion = 0xFF180038;
    public const int SoundMapSize = 370;

    public byte[] Bytes { get; }
    public uint Version { get; private set; }

    public Tr3Animation[] Animations { get; private set; } = [];
    public Tr3Model[] Models { get; private set; } = [];
    public ushort[] AnimCommands { get; private set; } = [];

    // Offsets (in bytes) of the sound tables, needed by the injector.
    public int SoundMapOffset { get; private set; }
    public int SoundDetailsCountOffset { get; private set; }
    public int SoundDetailsOffset { get; private set; }
    public int SampleIndicesCountOffset { get; private set; }
    public int SampleIndicesOffset { get; private set; }

    public short[] SoundMap { get; private set; } = [];
    public Tr3SoundDetails[] SoundDetails { get; private set; } = [];
    public uint[] SampleIndices { get; private set; } = [];

    public int NumRooms { get; private set; }

    private int _p;

    private Tr3Level(byte[] bytes) => Bytes = bytes;

    public static Tr3Level Load(string path)
    {
        var level = new Tr3Level(File.ReadAllBytes(path));
        level.Parse();
        return level;
    }

    public static Tr3Level FromBytes(byte[] bytes)
    {
        var level = new Tr3Level(bytes);
        level.Parse();
        return level;
    }

    // ---- low level cursor helpers ------------------------------------------------------------

    private uint U32()
    {
        Need(4);
        var v = BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(_p));
        _p += 4;
        return v;
    }

    private ushort U16()
    {
        Need(2);
        var v = BinaryPrimitives.ReadUInt16LittleEndian(Bytes.AsSpan(_p));
        _p += 2;
        return v;
    }

    private void Need(long n)
    {
        if (n < 0 || _p + n > Bytes.Length)
            throw new InvalidDataException($"Unexpected end of file at offset 0x{_p:X} (needed {n} bytes).");
    }

    private void Skip(long n)
    {
        Need(n);
        _p += (int)n;
    }

    // ---- parsing ------------------------------------------------------------------------------

    private void Parse()
    {
        _p = 0;
        Version = U32();
        if (Version != ExpectedVersion)
            throw new InvalidDataException(
                $"Not a TR3 PC level: version 0x{Version:X8} (expected 0x{ExpectedVersion:X8}).");

        Skip(768 + 1024);                       // Palette + Palette16
        uint numTextiles = U32();
        Skip((long)numTextiles * (65536 + 131072)); // Textile8 + Textile16
        Skip(4);                                // Unused

        NumRooms = U16();
        for (int r = 0; r < NumRooms; r++)
        {
            Skip(16);                           // tr_room_info
            uint dataWords = U32();
            Skip((long)dataWords * 2);          // raw room mesh data
            ushort numPortals = U16();
            Skip(numPortals * 32L);
            ushort numZ = U16();
            ushort numX = U16();
            Skip(numZ * numX * 8L);             // sectors
            Skip(4);                            // AmbientIntensity + LightMode
            ushort numLights = U16();
            Skip(numLights * 24L);              // tr3_room_light
            ushort numStatics = U16();
            Skip(numStatics * 20L);             // tr2/tr3 room static mesh
            Skip(2 + 2 + 1 + 1 + 1);            // AlternateRoom, Flags, WaterScheme, ReverbInfo, Filler
        }

        Skip(U32() * 2L);                       // FloorData
        Skip(U32() * 2L);                       // MeshData (words)
        Skip(U32() * 4L);                       // MeshPointers

        // Animations
        uint numAnims = U32();
        int animsOff = _p;
        Skip(numAnims * 32L);

        Skip(U32() * 6L);                       // StateChanges
        Skip(U32() * 8L);                       // AnimDispatches

        uint numAnimCmds = U32();
        int animCmdsOff = _p;
        Skip(numAnimCmds * 2L);

        Skip(U32() * 4L);                       // MeshTrees
        Skip(U32() * 2L);                       // Frames

        uint numModels = U32();
        int modelsOff = _p;
        Skip(numModels * 18L);

        Skip(U32() * 32L);                      // StaticMeshes
        Skip(U32() * 16L);                      // SpriteTextures
        Skip(U32() * 8L);                       // SpriteSequences
        Skip(U32() * 16L);                      // Cameras
        Skip(U32() * 16L);                      // SoundSources
        uint numBoxes = U32();
        Skip(numBoxes * 8L);                    // Boxes
        Skip(U32() * 2L);                       // Overlaps
        Skip(numBoxes * 20L);                   // Zones (10 * int16 per box)
        Skip(U32() * 2L);                       // AnimatedTextures (words)
        Skip(U32() * 20L);                      // ObjectTextures
        Skip(U32() * 24L);                      // Entities
        Skip(32 * 256);                         // LightMap
        Skip(U16() * 16L);                      // CinematicFrames
        Skip(U16());                            // DemoData

        SoundMapOffset = _p;
        Skip(SoundMapSize * 2);

        SoundDetailsCountOffset = _p;
        uint numDetails = U32();
        SoundDetailsOffset = _p;
        Skip(numDetails * 8L);

        SampleIndicesCountOffset = _p;
        uint numSamples = U32();
        SampleIndicesOffset = _p;
        Skip(numSamples * 4L);

        if (_p != Bytes.Length)
            throw new InvalidDataException(
                $"Parse ended at 0x{_p:X} but file length is 0x{Bytes.Length:X}. Layout mismatch.");

        // Materialise the tables we care about.
        Animations = new Tr3Animation[numAnims];
        for (int i = 0; i < numAnims; i++)
        {
            var s = Bytes.AsSpan(animsOff + i * 32, 32);
            Animations[i] = new Tr3Animation
            {
                Index = i,
                FrameOffset = BinaryPrimitives.ReadUInt32LittleEndian(s),
                FrameRate = s[4],
                FrameSize = s[5],
                StateId = BinaryPrimitives.ReadUInt16LittleEndian(s[6..]),
                Speed = BinaryPrimitives.ReadInt32LittleEndian(s[8..]),
                Accel = BinaryPrimitives.ReadInt32LittleEndian(s[12..]),
                FrameStart = BinaryPrimitives.ReadUInt16LittleEndian(s[16..]),
                FrameEnd = BinaryPrimitives.ReadUInt16LittleEndian(s[18..]),
                NextAnimation = BinaryPrimitives.ReadUInt16LittleEndian(s[20..]),
                NextFrame = BinaryPrimitives.ReadUInt16LittleEndian(s[22..]),
                NumStateChanges = BinaryPrimitives.ReadUInt16LittleEndian(s[24..]),
                StateChangeOffset = BinaryPrimitives.ReadUInt16LittleEndian(s[26..]),
                NumAnimCommands = BinaryPrimitives.ReadUInt16LittleEndian(s[28..]),
                AnimCommandOffset = BinaryPrimitives.ReadUInt16LittleEndian(s[30..]),
            };
        }

        AnimCommands = new ushort[numAnimCmds];
        for (int i = 0; i < numAnimCmds; i++)
            AnimCommands[i] = BinaryPrimitives.ReadUInt16LittleEndian(Bytes.AsSpan(animCmdsOff + i * 2));

        Models = new Tr3Model[numModels];
        for (int i = 0; i < numModels; i++)
        {
            var s = Bytes.AsSpan(modelsOff + i * 18, 18);
            Models[i] = new Tr3Model
            {
                Id = BinaryPrimitives.ReadUInt32LittleEndian(s),
                NumMeshes = BinaryPrimitives.ReadUInt16LittleEndian(s[4..]),
                StartingMesh = BinaryPrimitives.ReadUInt16LittleEndian(s[6..]),
                MeshTree = BinaryPrimitives.ReadUInt32LittleEndian(s[8..]),
                FrameOffset = BinaryPrimitives.ReadUInt32LittleEndian(s[12..]),
                Animation = BinaryPrimitives.ReadUInt16LittleEndian(s[16..]),
            };
        }

        SoundMap = new short[SoundMapSize];
        for (int i = 0; i < SoundMapSize; i++)
            SoundMap[i] = BinaryPrimitives.ReadInt16LittleEndian(Bytes.AsSpan(SoundMapOffset + i * 2));

        SoundDetails = new Tr3SoundDetails[numDetails];
        for (int i = 0; i < numDetails; i++)
        {
            var s = Bytes.AsSpan(SoundDetailsOffset + i * 8, 8);
            SoundDetails[i] = new Tr3SoundDetails(
                BinaryPrimitives.ReadUInt16LittleEndian(s), s[2], s[3], s[4], s[5],
                BinaryPrimitives.ReadUInt16LittleEndian(s[6..]));
        }

        SampleIndices = new uint[numSamples];
        for (int i = 0; i < numSamples; i++)
            SampleIndices[i] = BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(SampleIndicesOffset + i * 4));
    }

    // ---- anim command analysis ----------------------------------------------------------------

    /// <summary>Argument count for each TR3 anim command type, or -1 when unknown.</summary>
    private static int ArgCount(int type) => type switch
    {
        1 => 3, // SetPosition
        2 => 2, // JumpDistance
        3 => 0, // EmptyHands
        4 => 0, // Kill
        5 => 2, // PlaySound
        6 => 2, // FlipEffect
        _ => -1,
    };

    /// <summary>Returns every PlaySound command of every animation.</summary>
    public List<PlaySoundCommand> FindPlaySoundCommands()
    {
        var result = new List<PlaySoundCommand>();
        foreach (var anim in Animations)
        {
            int w = anim.AnimCommandOffset;
            for (int c = 0; c < anim.NumAnimCommands; c++)
            {
                if (w >= AnimCommands.Length) break;
                int type = AnimCommands[w];
                int args = ArgCount(type);
                if (args < 0 || w + 1 + args > AnimCommands.Length) break;
                if (type == 5)
                    result.Add(new PlaySoundCommand(anim.Index, AnimCommands[w + 1], AnimCommands[w + 2], w));
                w += 1 + args;
            }
        }
        return result;
    }

    /// <summary>Index range [first, endExclusive) of the animations owned by the model with this ID.</summary>
    public (int First, int EndExclusive)? GetModelAnimationRange(uint modelId)
    {
        var model = Models.FirstOrDefault(m => m.Id == modelId);
        if (model is null) return null;
        int first = model.Animation;
        int end = Animations.Length;
        foreach (var m in Models)
            if (m.Animation > first && m.Animation < end) end = m.Animation;
        return (first, end);
    }
}
