using TR3PickupInjector;

internal static partial class Commands
{
    public const int LaraModelId = 0;

    // ---- shared helpers -----------------------------------------------------------------------

    public static string? Opt(string[] a, string name)
    {
        for (int i = 0; i < a.Length - 1; i++)
            if (string.Equals(a[i], name, StringComparison.OrdinalIgnoreCase)) return a[i + 1];
        return null;
    }

    public static bool Flag(string[] a, string name) =>
        a.Any(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase));

    public static string? ResolveSfx(string levelPath, string[] a)
    {
        var explicitPath = Opt(a, "--sfx");
        if (explicitPath is not null) return explicitPath;
        var dir = Path.GetDirectoryName(Path.GetFullPath(levelPath))!;
        var guess = Path.Combine(dir, "MAIN.SFX");
        return File.Exists(guess) ? guess : null;
    }

    // ---- info ---------------------------------------------------------------------------------

    public static int Info(string[] a)
    {
        if (a.Length == 0) throw new ArgumentException("missing level path");
        var level = Tr3Level.Load(a[0]);
        Console.WriteLine($"Level: {a[0]}");
        Console.WriteLine($"  version 0x{level.Version:X8}, rooms {level.NumRooms}, animations {level.Animations.Length}, " +
                          $"anim commands {level.AnimCommands.Length}, models {level.Models.Length}");
        Console.WriteLine($"  sound details {level.SoundDetails.Length}, sample indices {level.SampleIndices.Length}");

        var lara = level.GetModelAnimationRange(LaraModelId);
        if (lara is { } r)
            Console.WriteLine($"  Lara (model {LaraModelId}) animations: {r.First}..{r.EndExclusive - 1}");
        else
            Console.WriteLine("  Lara model not found");

        Console.WriteLine();
        Console.WriteLine("PlaySound anim commands with sound id 62:");
        foreach (var c in level.FindPlaySoundCommands().Where(c => c.SoundId == 62))
        {
            var anim = level.Animations[c.AnimIndex];
            bool isLara = lara is { } lr && c.AnimIndex >= lr.First && c.AnimIndex < lr.EndExclusive;
            Console.WriteLine($"  anim {c.AnimIndex} (state {anim.StateId}, frames {anim.FrameStart}-{anim.FrameEnd}, " +
                              $"lara={isLara}) frame {c.Frame} raw=0x{c.RawSoundArg:X4}");
        }

        Console.WriteLine();
        Console.WriteLine($"SoundMap[62] = {level.SoundMap[62]}");

        Console.WriteLine();
        Console.WriteLine("Active SoundMap entries:");
        for (int i = 0; i < level.SoundMap.Length; i++)
        {
            short d = level.SoundMap[i];
            if (d < 0) continue;
            string text = d < level.SoundDetails.Length ? level.SoundDetails[d].ToString() : "<out of range>";
            var det = d < level.SoundDetails.Length ? level.SoundDetails[d] : default;
            string idx = d < level.SoundDetails.Length && det.Sample + Math.Max(1, det.NumSamples) <= level.SampleIndices.Length
                ? string.Join(",", Enumerable.Range(det.Sample, Math.Max(1, det.NumSamples)).Select(k => level.SampleIndices[k]))
                : "?";
            Console.WriteLine($"  id {i,3} -> details {d,3}: {text} => sfx [{idx}]");
        }

        var sfxPath = ResolveSfx(a[0], a);
        if (sfxPath is not null)
        {
            var sfx = SfxFile.Load(sfxPath);
            Console.WriteLine();
            Console.WriteLine($"MAIN.SFX: {sfxPath} -> {sfx.Samples.Count} samples");
            var used = level.SampleIndices.ToHashSet();
            Console.WriteLine($"  samples referenced by this level: {used.Count}");
        }
        return 0;
    }

    // ---- sfx-list -----------------------------------------------------------------------------

    public static int SfxList(string[] a)
    {
        if (a.Length == 0) throw new ArgumentException("missing MAIN.SFX path");
        var sfx = SfxFile.Load(a[0]);
        var extract = Opt(a, "--extract");
        if (extract is not null) Directory.CreateDirectory(extract);
        foreach (var s in sfx.Samples)
        {
            var info = SfxFile.Describe(sfx.GetWav(s.Index));
            Console.WriteLine($"  #{s.Index,3}  offset 0x{s.Offset:X8}  {s.Length,8} bytes  {(info?.ToString() ?? "unparsable")}");
            if (extract is not null)
                File.WriteAllBytes(Path.Combine(extract, $"sample_{s.Index:D3}.wav"), sfx.GetWav(s.Index).ToArray());
        }
        Console.WriteLine($"{sfx.Samples.Count} samples.");
        return 0;
    }
}
