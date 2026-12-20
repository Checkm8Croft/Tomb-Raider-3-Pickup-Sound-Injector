using TR3PickupInjector;

internal static partial class Commands
{
    private static readonly HashSet<string> ValueOptions = new(StringComparer.OrdinalIgnoreCase)
    {
        "--sfx", "--sample", "--wav", "--sound-id", "--volume", "--range", "--chance", "--pitch", "--mode", "--out-dir",
    };

    private static int ParseInt(string? s, string name, int min, int max, int fallback)
    {
        if (s is null) return fallback;
        if (!int.TryParse(s, out int v) || v < min || v > max)
            throw new ArgumentException($"{name} must be an integer in {min}..{max}");
        return v;
    }

    public static int Inject(string[] a)
    {
        // ---- arguments ----
        var inputs = new List<string>();
        for (int i = 0; i < a.Length; i++)
        {
            if (a[i].StartsWith("--", StringComparison.Ordinal))
            {
                if (ValueOptions.Contains(a[i])) i++;
            }
            else inputs.Add(a[i]);
        }
        if (inputs.Count == 0) throw new ArgumentException("no level file or directory given");

        var levelFiles = new List<string>();
        foreach (var path in inputs)
        {
            if (Directory.Exists(path))
                levelFiles.AddRange(Directory.GetFiles(path, "*.TR2").OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
            else if (File.Exists(path)) levelFiles.Add(path);
            else throw new ArgumentException($"not found: {path}");
        }

        int soundId = ParseInt(Opt(a, "--sound-id"), "--sound-id", 0, Tr3Level.SoundMapSize - 1, 62);
        int mode = ParseInt(Opt(a, "--mode"), "--mode", 0, 3, 0);
        ushort chars = (ushort)(0x0004 | mode
            | (Flag(a, "--random-pitch") ? 0x2000 : 0)
            | (Flag(a, "--random-gain") ? 0x4000 : 0));
        var sp = new SoundParams(
            soundId,
            (byte)ParseInt(Opt(a, "--volume"), "--volume", 0, 255, 204),
            (byte)ParseInt(Opt(a, "--range"), "--range", 0, 255, 13),
            (byte)ParseInt(Opt(a, "--chance"), "--chance", 0, 255, 0),
            (byte)ParseInt(Opt(a, "--pitch"), "--pitch", 0, 255, 0),
            chars);

        bool force = Flag(a, "--force");
        bool dryRun = Flag(a, "--dry-run");
        bool noCheck = Flag(a, "--no-check");
        var outDir = Opt(a, "--out-dir");
        var wavPath = Opt(a, "--wav");
        var sampleOpt = Opt(a, "--sample");
        if ((wavPath is null) == (sampleOpt is null))
            throw new ArgumentException("specify exactly one of --wav <file.wav> or --sample <MAIN.SFX index>");

        // ---- MAIN.SFX ----
        var sfxPath = ResolveSfx(levelFiles[0], a);
        SfxFile? sfx = sfxPath is null ? null : SfxFile.Load(sfxPath);
        if (sfx is null && wavPath is not null)
            throw new ArgumentException("--wav needs MAIN.SFX (not found next to the level; pass --sfx)");

        bool sfxChanged = false;
        int sfxSample;
        if (wavPath is not null)
        {
            var canon = WavTools.Normalize(File.ReadAllBytes(wavPath), Flag(a, "--keep-rate"), out var desc);
            Console.WriteLine($"WAV: {wavPath}: {desc}");
            int existing = sfx!.Samples.FindIndex(s => sfx.GetWav(s.Index).SequenceEqual(canon));
            if (existing >= 0)
            {
                sfxSample = existing;
                Console.WriteLine($"MAIN.SFX already contains this sample as #{existing}; reusing it.");
            }
            else
            {
                sfxSample = sfx.Append(canon);
                sfxChanged = true;
                Console.WriteLine($"MAIN.SFX: appended as sample #{sfxSample} (now {sfx.Samples.Count} samples).");
            }
        }
        else
        {
            sfxSample = ParseInt(sampleOpt, "--sample", 0, int.MaxValue, 0);
            if (sfx is not null && sfxSample >= sfx.Samples.Count)
                throw new ArgumentException($"MAIN.SFX only has {sfx.Samples.Count} samples (0..{sfx.Samples.Count - 1})");
            Console.WriteLine($"Using existing MAIN.SFX sample #{sfxSample}.");
        }

        // ---- levels ----
        var pending = new List<(string Path, byte[] Bytes)>();
        foreach (var file in levelFiles)
        {
            Console.WriteLine();
            Console.WriteLine($"{Path.GetFileName(file)}:");
            Tr3Level level;
            try { level = Tr3Level.Load(file); }
            catch (InvalidDataException ex)
            {
                Console.WriteLine($"  skipped: {ex.Message}");
                continue;
            }

            var lara = level.GetModelAnimationRange(LaraModelId);
            var hits = level.FindPlaySoundCommands()
                .Where(c => c.SoundId == soundId && lara is { } r && c.AnimIndex >= r.First && c.AnimIndex < r.EndExclusive)
                .ToList();
            foreach (var h in hits)
            {
                var an = level.Animations[h.AnimIndex];
                Console.WriteLine($"  Lara anim {h.AnimIndex} plays sound {soundId} at frame {h.Frame} " +
                                  $"(relative {h.Frame - an.FrameStart}).");
            }
            if (hits.Count == 0 && !noCheck)
            {
                Console.WriteLine($"  skipped: no Lara animation plays sound {soundId} (use --no-check to inject anyway).");
                continue;
            }

            InjectResult res;
            try { res = Injector.Inject(level, sp, sfxSample, force); }
            catch (InvalidOperationException ex)
            {
                Console.WriteLine($"  skipped: {ex.Message}");
                continue;
            }

            // Verify by re-parsing the produced image.
            var check = Tr3Level.FromBytes(res.NewBytes);
            var d = check.SoundDetails[check.SoundMap[soundId]];
            if (check.SampleIndices[d.Sample] != (uint)sfxSample)
                throw new InvalidDataException("internal verification failed: sample index mismatch");

            Console.WriteLine($"  SoundMap[{soundId}] -> details {res.DetailsIndex}" +
                              (res.UpdatedInPlace ? " (replaced)" : " (new)") +
                              $", SampleIndices[{res.SampleIndicesSlot}] = {sfxSample}" +
                              (res.ReusedSlot ? " (existing)" : " (new)") +
                              $", file {level.Bytes.Length} -> {res.NewBytes.Length} bytes");
            pending.Add((file, res.NewBytes));
        }

        Console.WriteLine();
        if (pending.Count == 0)
        {
            Console.WriteLine("Nothing to do.");
            return 0;
        }
        if (dryRun)
        {
            Console.WriteLine($"Dry run: {pending.Count} level(s) would be patched; no file written.");
            return 0;
        }

        // ---- write ----
        if (outDir is not null) Directory.CreateDirectory(outDir);

        foreach (var (path, bytes) in pending)
            WriteWithBackup(path, bytes, outDir);

        if (sfx is not null && sfxPath is not null && (sfxChanged || outDir is not null))
            WriteWithBackup(sfxPath, sfx.Bytes, outDir);

        Console.WriteLine($"Patched {pending.Count} level(s)" +
                          (outDir is null ? " in place (originals saved as .bak)." : $" into {outDir}."));
        return 0;
    }

    private static void WriteWithBackup(string path, byte[] bytes, string? outDir)
    {
        if (outDir is not null)
        {
            var dest = Path.Combine(outDir, Path.GetFileName(path));
            File.WriteAllBytes(dest, bytes);
            Console.WriteLine($"  wrote {dest}");
            return;
        }
        var bak = path + ".bak";
        if (!File.Exists(bak))
        {
            File.Copy(path, bak);
            Console.WriteLine($"  backup {bak}");
        }
        File.WriteAllBytes(path, bytes);
        Console.WriteLine($"  wrote {path}");
    }
}
