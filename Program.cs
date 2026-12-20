using TR3PickupInjector;

return Cli.Run(args);

internal static class Cli
{
    public static int Run(string[] args)
    {
        try
        {
            if (args.Length == 0) return Usage();
            switch (args[0].ToLowerInvariant())
            {
                case "info": return Commands.Info(args[1..]);
                case "sfx-list": return Commands.SfxList(args[1..]);
                case "inject": return Commands.Inject(args[1..]);
                default: return Usage();
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException or InvalidOperationException)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return 1;
        }
    }

    private static int Usage()
    {
        Console.WriteLine("TR3PickupInjector");
        Console.WriteLine("  info     <level.TR2> [--sfx MAIN.SFX]");
        Console.WriteLine("  sfx-list <MAIN.SFX> [--extract <dir>]");
        Console.WriteLine("  inject   <level.TR2|dir>... (--wav <file.wav> | --sample <n>) [--sfx MAIN.SFX] [--sound-id 62]");
        Console.WriteLine("           [--volume 204] [--range 13] [--chance 0] [--pitch 0] [--mode 0] [--random-pitch] [--random-gain]");
        Console.WriteLine("           [--keep-rate] [--out-dir <dir>] [--force] [--no-check] [--dry-run]");
        return 2;
    }
}
