using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Screenshots;

internal static class SampleData
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string CreateFakeGame(string root)
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "CONSTANCE.exe"), string.Empty);
        Directory.CreateDirectory(Path.Combine(root, "CONSTANCE_Data"));
        File.WriteAllText(Path.Combine(root, "winhttp.dll"), string.Empty);
        File.WriteAllText(Path.Combine(root, "doorstop_config.ini"), "[General]\nenable = true\n");

        Directory.CreateDirectory(Path.Combine(root, "BepInEx", "core"));
        File.WriteAllText(Path.Combine(root, "BepInEx", "core", "BepInEx.dll"), string.Empty);
        File.WriteAllText(Path.Combine(root, "BepInEx", "LogOutput.log"),
            "[Message: BepInEx] BepInEx 5.4.23 - Constance\n[Info    : ConstanceKit] Loaded.\n");

        string configDirectory = Path.Combine(root, "BepInEx", "config", "constancekit");
        Directory.CreateDirectory(configDirectory);
        File.WriteAllText(Path.Combine(configDirectory, "game.json"),
            """{ "gameVersion": "1.0.0", "unityVersion": "6000.3.23f1" }""");

        WritePluginManifest(
            Path.Combine(root, "BepInEx", "plugins", "constance-modding.constancekit"),
            "constance-modding.constancekit",
            "ConstanceKit",
            "1.0.0",
            "Required library plugin for Constance mods.");
        WritePluginManifest(
            Path.Combine(root, "BepInEx", "plugins", "net.itsthesky.ConstanceDifficultyTweaker"),
            "net.itsthesky.ConstanceDifficultyTweaker",
            "Difficulty Tweaker",
            "1.2.0",
            "Tweak enemy damage, health and spawn rates.");

        // No manifest.json: the manager shows it as an unindexed mod.
        Directory.CreateDirectory(Path.Combine(root, "BepInEx", "plugins-disabled", "net.example.OldTuning"));

        return root;
    }

    public static string CreateSampleMeta(string workDirectory)
    {
        string imagesDirectory = Path.Combine(workDirectory, "meta-images");
        Directory.CreateDirectory(imagesDirectory);
        string Uri(string name) => "file:///" + Path.Combine(imagesDirectory, name).Replace('\\', '/');

        CreateIconPng(Path.Combine(imagesDirectory, "banner.png"), 1100, 300, 0x5B, 0x5C, 0xD6);
        (string Name, byte R, byte G, byte B)[] shots =
        [
            ("shot1.png", 0xE5, 0x48, 0x4D),
            ("shot2.png", 0x46, 0xA7, 0x58),
            ("shot3.png", 0xD6, 0xA7, 0x46),
        ];
        foreach ((string name, byte r, byte g, byte b) in shots)
        {
            CreateIconPng(Path.Combine(imagesDirectory, name), 1280, 720, r, g, b);
        }

        var meta = new Dictionary<string, object>
        {
            ["net.itsthesky.ConstanceDifficultyTweaker"] = new
            {
                id = "net.itsthesky.ConstanceDifficultyTweaker",
                summary = "Tune enemy damage, health and spawn rates to your liking.",
                descriptionMarkdown = "## About\n\nThis mod exposes the **difficulty** values of the game.\n\n- Enemy damage and health multipliers\n- Spawn rate tuning\n\nSee the [website](https://example.invalid) for the full guide.",
                links = new { },
                banner = new { url = Uri("banner.png"), thumbUrl = Uri("banner.png"), width = 1100, height = 300 },
                screenshots = shots.Select((s, i) => new
                {
                    url = Uri(s.Name),
                    thumbUrl = Uri(s.Name),
                    caption = $"Sample screenshot {i + 1}",
                    width = 1280,
                    height = 720,
                }).ToArray(),
                rating = new { average = 4.6, count = 27 },
                commentCount = 12,
                pageUrl = "https://example.invalid/mods/net.itsthesky.ConstanceDifficultyTweaker",
                updatedAt = "2026-12-10T00:00:00+00:00",
            },
        };
        string path = Path.Combine(workDirectory, "meta.json");
        File.WriteAllText(path, JsonSerializer.Serialize(
            new { schemaVersion = 1, generatedAt = "2026-12-10T00:00:00+00:00", mods = meta },
            new JsonSerializerOptions { WriteIndented = true }));
        return path;
    }

    public static string CreateSampleDatabase(string workDirectory)
    {
        string iconsDirectory = Path.Combine(workDirectory, "icons");
        Directory.CreateDirectory(iconsDirectory);

        (byte R, byte G, byte B)[] palette =
        [
            (0xF9, 0xE9, 0xD3),
            (0xE5, 0x48, 0x4D),
            (0x46, 0xA7, 0x58),
            (0x5B, 0x5C, 0xD6),
            (0xD6, 0xA7, 0x46),
            (0x8E, 0x8E, 0x99),
        ];

        string[] iconUris = new string[palette.Length];
        for (int i = 0; i < palette.Length; i++)
        {
            string iconPath = Path.Combine(iconsDirectory, $"icon{i}.png");
            CreateIconPng(iconPath, 32, 32, palette[i].R, palette[i].G, palette[i].B);
            iconUris[i] = "file:///" + iconPath.Replace('\\', '/');
        }

        string oldTuning = Path.Combine(workDirectory, "game", "BepInEx", "plugins-disabled", "net.example.OldTuning");
        if (Directory.Exists(oldTuning))
        {
            CreateIconPng(Path.Combine(oldTuning, "icon.png"), 32, 32, 0x8E, 0x8E, 0x99);
        }

        object database = new
        {
            schemaVersion = 1,
            generatedAt = DateTimeOffset.UtcNow,
            mods = new object[]
            {
                Mod("bepinex", "BepInEx", "BepInEx team",
                    "The hooking library every Constance mod relies on.",
                    "BepInEx/BepInEx", iconUris[0], ["utility"], required: true, downloads: 1_284_000,
                    Version("5.4.23.2", 0, 1_742_848, null, null, "2024-06-01T12:00:00Z")),
                Mod("constance-modding.constancekit", "ConstanceKit", "Constance Modding",
                    "Required library plugin: version reporting, mod config and shared helpers.",
                    "constance-modding/ConstanceKit", iconUris[1], ["utility", "library"], required: true, downloads: 48_210,
                    Version("1.0.0", 1, 96_256, ">=1.0.0", new { bepinex = "^5.4.21" }, "2026-11-20T09:30:00Z"),
                    Version("0.9.0", 2, 90_112, ">=1.0.0", new { bepinex = "^5.4.21" }, "2026-10-02T15:10:00Z")),
                Mod("net.itsthesky.ConstanceDifficultyTweaker", "Difficulty Tweaker", "itsthesky",
                    "Tune enemy damage, health and spawn rates without touching the game files.",
                    "constance-modding/DifficultyTweaker", iconUris[2], ["gameplay", "difficulty"],
                    required: false, downloads: 12_754,
                    Version("1.3.0", 3, 55_296, ">=1.0.0", Deps("constance-modding.constancekit", "^1.0.0"), "2026-12-01T18:45:00Z"),
                    Version("1.2.0", 4, 52_736, ">=1.0.0", Deps("constance-modding.constancekit", "^1.0.0"), "2026-11-05T11:20:00Z"),
                    Version("1.1.0", 5, 49_152, ">=0.9.0", Deps("constance-modding.constancekit", "^0.9.0"), "2026-10-12T08:00:00Z")),
                Mod("constance-modding.FasterLoading", "Faster Loading", "Constance Modding",
                    "Skips the intro videos and caches shaders for faster startups.",
                    "constance-modding/FasterLoading", iconUris[3], ["performance"],
                    required: false, downloads: 9_312,
                    Version("0.3.1", 6, 21_504, null, null, "2026-11-28T14:00:00Z")),
                Mod("constance-modding.MusicPlayer", "Music Player", "mod author",
                    "Play custom soundtracks from a folder of your choice.",
                    "constance-modding/MusicPlayer", iconUris[4], ["audio", "qol"],
                    required: false, downloads: 6_048,
                    Version("0.5.0", 7, 133_120, null, null, "2026-11-15T20:30:00Z")),
                Mod("net.example.DebugTools", "Debug Tools", "example",
                    "On-screen overlays: FPS, draw calls and input debug.",
                    "example/DebugTools", iconUris[5], ["utility", "debug"],
                    required: false, downloads: 2_531,
                    Version("0.2.0", 8, 38_912, null, null, "2026-09-30T10:00:00Z")),
            },
        };

        string databasePath = Path.Combine(workDirectory, "database.json");
        File.WriteAllText(databasePath, JsonSerializer.Serialize(database, JsonOptions));
        return databasePath;
    }

    private static Dictionary<string, string> Deps(string id, string range) => new() { [id] = range };

    private static object Mod(string id, string name, string author, string description, string repo,
        string icon, string[] tags, bool required, int downloads, params object[] versions) => new
        {
            id,
            name,
            author,
            description,
            repo,
            icon,
            tags,
            required,
            hidden = false,
            pinned = false,
            downloads,
            versions,
        };

    private static object Version(string version, int shaSeed, long size, string? gameVersion,
        object? dependencies, string publishedAt) => new
        {
            version,
            url = $"https://github.com/constance-modding/releases/download/v{version}/mod.zip",
            sha256 = FakeSha(shaSeed),
            size,
            gameVersion,
            dependencies = dependencies ?? new { },
            conflicts = new string[0],
            publishedAt,
        };

    private static string FakeSha(int seed)
    {
        const string hex = "0123456789abcdef";
        var characters = new char[64];
        for (int i = 0; i < characters.Length; i++)
        {
            characters[i] = hex[(seed * 31 + i * 7 + seed) % hex.Length];
        }

        return new string(characters);
    }

    private static void CreateIconPng(string path, int width, int height, byte r, byte g, byte b)
    {
        int stride = width * 4;
        var pixels = new byte[height * stride];
        for (int y = 0; y < height; y++)
        {
            byte shade = (byte)(y * 255 / Math.Max(1, height - 1) / 4);
            byte blue = (byte)Math.Clamp(b - shade, 0, 255);
            byte green = (byte)Math.Clamp(g - shade, 0, 255);
            byte red = (byte)Math.Clamp(r - shade, 0, 255);
            for (int x = 0; x < width; x++)
            {
                int offset = y * stride + x * 4;
                pixels[offset] = blue;
                pixels[offset + 1] = green;
                pixels[offset + 2] = red;
                pixels[offset + 3] = 255;
            }
        }

        GCHandle handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            using var bitmap = new WriteableBitmap(
                PixelFormat.Bgra8888, AlphaFormat.Premul, handle.AddrOfPinnedObject(),
                new PixelSize(width, height), new Vector(96, 96), stride);
            bitmap.Save(path, PngBitmapEncoderOptions.Default);
        }
        finally
        {
            handle.Free();
        }
    }

    private static void WritePluginManifest(string directory, string id, string name, string version, string description)
    {
        Directory.CreateDirectory(directory);
        object manifest = new
        {
            id,
            name,
            author = "screenshots",
            version,
            description,
            gameVersion = "1.0.0",
            dependencies = id.Contains("DifficultyTweaker", StringComparison.Ordinal)
                ? (object)Deps("constance-modding.constancekit", "^1.0.0")
                : new Dictionary<string, string>(),
            conflicts = new string[0],
        };
        File.WriteAllText(Path.Combine(directory, "manifest.json"), JsonSerializer.Serialize(manifest, JsonOptions));
    }
}