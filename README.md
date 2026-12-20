# TR3PickupInjector

Injects a Lara pickup sound into Tomb Raider III (PC) level files (`.TR2`, version `0xFF180038`).

TR3 already ships Lara's Pickup animation (anim 135) with a PlaySound command for sound id 62
(relative frame 29), but the levels have `SoundMap[62] = -1` and MAIN.SFX has no sample for it.
The tool adds what is missing:

1. appends a WAV to `MAIN.SFX` (converted to 16-bit mono 22050 Hz, canonical 44-byte header);
2. appends a `tr3_sound_details` record and a `SampleIndices` entry to the level;
3. sets `SoundMap[62]` to the new details record.

Only the tail of the level (SoundMap / SoundDetails / SampleIndices) is rewritten; everything
before `SoundMap` is byte-identical. The result is re-parsed and verified before writing.

Format reference: TRosettaStone, section 10.3 (TR3 level format) and 8.3 (sound structures).

## Build

    dotnet build -c Release

## Usage

    TR3PickupInjector info <level.TR2> [--sfx MAIN.SFX]
    TR3PickupInjector sfx-list <MAIN.SFX> [--extract <dir>]
    TR3PickupInjector inject <level.TR2 | directory>... (--wav <file.wav> | --sample <n>)
        [--sfx MAIN.SFX] [--sound-id 62] [--volume 204] [--range 13] [--chance 0] [--pitch 0]
        [--mode 0] [--random-pitch] [--random-gain] [--keep-rate]
        [--out-dir <dir>] [--force] [--no-check] [--dry-run]

* `MAIN.SFX` is looked up next to the first level unless `--sfx` is given.
* Without `--out-dir` files are patched in place; the first original is kept as `<file>.bak`.
* Re-running with the same WAV reuses the sample already present in `MAIN.SFX`.
* A level already mapped for the sound id is skipped unless `--force` (then the record is replaced in place).
* Levels where Lara has no PlaySound command for the id are skipped unless `--no-check`.
* `--sample n` reuses an existing MAIN.SFX sample instead of adding a WAV (`sfx-list --extract` to audition).

## Example

    TR3PickupInjector inject "C:\Games\TR3\DATA" --wav aha.wav --dry-run
    TR3PickupInjector inject "C:\Games\TR3\DATA" --wav aha.wav
