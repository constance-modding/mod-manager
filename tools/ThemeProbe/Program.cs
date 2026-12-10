using System.Text;
using System.Text.RegularExpressions;
using Manager.Core.GameData;
using Manager.Theme;

string? gameDir = null;
string? outPath = null;
string? filter = null;
string? cacheDir = null;
string? mapPath = null;
string? command = null;

for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "list":
        case "export":
        case "roles":
            command ??= args[i];
            break;
        case "--game":
            if (i + 1 < args.Length) gameDir = args[++i];
            break;
        case "--out":
            if (i + 1 < args.Length) outPath = args[++i];
            break;
        case "--filter":
            if (i + 1 < args.Length) filter = args[++i];
            break;
        case "--cache":
            if (i + 1 < args.Length) cacheDir = args[++i];
            break;
        case "--map":
            if (i + 1 < args.Length) mapPath = args[++i];
            break;
    }
}

if (command == null || gameDir == null || outPath == null)
{
    Console.Error.WriteLine("Usage:");
    Console.Error.WriteLine("  ThemeProbe list   --game <dir> --out <assets.md> [--cache <dir>]");
    Console.Error.WriteLine("  ThemeProbe export --game <dir> --filter <regex> --out <dir> [--cache <dir>]");
    Console.Error.WriteLine("  ThemeProbe roles  --game <dir> --out <dir> [--cache <dir>] [--map <theme-map.json>]");
    return 1;
}

cacheDir ??= Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "ConstanceModManager");

if (!Directory.Exists(gameDir))
{
    Console.Error.WriteLine($"Game directory not found: {gameDir}");
    return 1;
}

ThemeMap? map = null;
Func<string, bool>? includeFilter = null;
if (command == "roles")
{
    map = mapPath != null ? ThemeMap.LoadFromFile(mapPath) : ThemeMap.LoadFromEmbeddedResource();
    includeFilter = BuildMapIncludeFilter(map);
}

Console.WriteLine($"Opening game data: {gameDir}");
Console.WriteLine($"Cache directory:   {cacheDir}");
using UnityGameData gameData = UnityGameData.Open(gameDir, cacheDir, includeFilter);

Console.WriteLine($"Unity version:     {gameData.UnityVersion}");
Console.WriteLine($"Application version: {gameData.ApplicationVersion ?? "(unknown)"}");
Console.WriteLine($"Class data loaded: {gameData.ClassDataLoaded}");
Console.WriteLine($"Source files ({gameData.SourceFiles.Count}):");
foreach (string source in gameData.SourceFiles)
{
    Console.WriteLine($"  - {source}");
}

if (command == "list")
{
    return RunList(gameData, outPath);
}

if (command == "roles")
{
    return RunRoles(gameData, outPath, map!);
}

return RunExport(gameData, outPath, filter);

static Func<string, bool> BuildMapIncludeFilter(ThemeMap map)
{
    var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "data.unity3d" };
    foreach (ThemeRoleEntry entry in map.Roles.Values)
    {
        if (!string.IsNullOrEmpty(entry.Source))
        {
            sources.Add(entry.Source);
        }
    }

    return fileName => sources.Contains(fileName);
}

static int RunList(UnityGameData gameData, string outPath)
{
    Console.WriteLine("Enumerating assets...");
    IReadOnlyList<GameAssetInfo> sprites = gameData.EnumerateAssets(GameAssetKind.Sprite);
    IReadOnlyList<GameAssetInfo> textures = gameData.EnumerateAssets(GameAssetKind.Texture2D);
    IReadOnlyList<GameAssetInfo> fonts = gameData.EnumerateAssets(GameAssetKind.Font);
    IReadOnlyList<GameAssetInfo> tmpFonts = gameData.EnumerateAssets(GameAssetKind.TextMeshProFont);

    var sb = new StringBuilder();
    sb.AppendLine("# Constance game assets");
    sb.AppendLine();
    sb.AppendLine($"- Game directory: `{gameData.GameDirectory}`");
    sb.AppendLine($"- Unity version: `{gameData.UnityVersion}`");
    sb.AppendLine($"- Application version: {gameData.ApplicationVersion ?? "`(unknown)`"}");
    sb.AppendLine($"- Class data (tpk) loaded: {(gameData.ClassDataLoaded ? "yes" : "no")}");
    sb.AppendLine($"- Source files: {gameData.SourceFiles.Count}");
    sb.AppendLine();
    sb.AppendLine($"| Kind | Count |");
    sb.AppendLine($"|---|---|");
    sb.AppendLine($"| Sprite | {sprites.Count} |");
    sb.AppendLine($"| Texture2D | {textures.Count} |");
    sb.AppendLine($"| Font | {fonts.Count} |");
    sb.AppendLine($"| TextMeshPro font | {tmpFonts.Count} |");
    sb.AppendLine();

    WriteSpriteTable(sb, "Sprites", sprites);
    WriteTextureTable(sb, "Texture2D", textures);
    WriteFontTable(sb, "Font", fonts);
    WriteFontTable(sb, "TextMeshPro fonts", tmpFonts);

    File.WriteAllText(outPath, sb.ToString(), Encoding.UTF8);
    Console.WriteLine($"Wrote {sprites.Count + textures.Count + fonts.Count + tmpFonts.Count} assets to {outPath}");
    return 0;
}

static void WriteSpriteTable(StringBuilder sb, string title, IReadOnlyList<GameAssetInfo> assets)
{
    sb.AppendLine($"## {title} ({assets.Count})");
    sb.AppendLine();
    sb.AppendLine("| Name | Size | Source | PathId | Rect (x,y,w,h) | Border (l,b,r,t) | Atlas |");
    sb.AppendLine("|---|---|---|---|---|---|---|");
    foreach (GameAssetInfo a in assets.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase))
    {
        string size = a.Width > 0 && a.Height > 0 ? $"{a.Width}x{a.Height}" : "-";
        string rect = a.Rect is { } r ? $"{Num(r.X)},{Num(r.Y)},{Num(r.Width)},{Num(r.Height)}" : "-";
        string border = a.Border is { } b ? $"{Num(b.Left)},{Num(b.Bottom)},{Num(b.Right)},{Num(b.Top)}" : "-";
        string atlas = a.TextureSourceFile != null ? $"{Escape(a.TextureSourceFile)}#{a.TexturePathId}" : "-";
        sb.AppendLine($"| {Escape(a.Name)} | {size} | {Escape(a.SourceFile)} | {a.PathId} | {rect} | {border} | {atlas} |");
    }

    sb.AppendLine();
}

static void WriteTextureTable(StringBuilder sb, string title, IReadOnlyList<GameAssetInfo> assets)
{
    sb.AppendLine($"## {title} ({assets.Count})");
    sb.AppendLine();
    sb.AppendLine("| Name | Size | Source | PathId |");
    sb.AppendLine("|---|---|---|---|");
    foreach (GameAssetInfo a in assets.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase))
    {
        string size = a.Width > 0 && a.Height > 0 ? $"{a.Width}x{a.Height}" : "-";
        sb.AppendLine($"| {Escape(a.Name)} | {size} | {Escape(a.SourceFile)} | {a.PathId} |");
    }

    sb.AppendLine();
}

static void WriteFontTable(StringBuilder sb, string title, IReadOnlyList<GameAssetInfo> assets)
{
    sb.AppendLine($"## {title} ({assets.Count})");
    sb.AppendLine();
    sb.AppendLine("| Name | Source | PathId |");
    sb.AppendLine("|---|---|---|");
    foreach (GameAssetInfo a in assets.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase))
    {
        sb.AppendLine($"| {Escape(a.Name)} | {Escape(a.SourceFile)} | {a.PathId} |");
    }

    sb.AppendLine();
}

static int RunRoles(UnityGameData gameData, string outDir, ThemeMap map)
{
    Directory.CreateDirectory(outDir);
    int exported = 0;

    foreach ((string role, ThemeRoleEntry entry) in map.Roles)
    {
        GameAssetInfo? asset = ThemeAssetCache.Resolve(gameData, entry);
        if (asset == null)
        {
            Console.WriteLine($"  [MISS] {role}: '{entry.Name}' not found");
            continue;
        }

        try
        {
            if (entry.AssetKind == ThemeAssetKind.Font)
            {
                byte[]? fontData = gameData.ReadFontData(asset);
                if (fontData == null || fontData.Length == 0)
                {
                    Console.WriteLine($"  [SKIP] {role}: empty font data");
                    continue;
                }

                string ext = GameAssetNaming.DetectFontExtension(fontData);
                File.WriteAllBytes(Path.Combine(outDir, role + ext), fontData);
            }
            else
            {
                byte[]? png = entry.AssetKind == ThemeAssetKind.Sprite
                    ? gameData.ReadSpritePng(asset)
                    : gameData.ReadTexturePng(asset);
                if (png == null)
                {
                    Console.WriteLine($"  [SKIP] {role}: no png");
                    continue;
                }

                File.WriteAllBytes(Path.Combine(outDir, role + ".png"), png);
            }

            Console.WriteLine($"  [OK] {role} <- {asset.Name} ({asset.SourceFile}#{asset.PathId})");
            exported++;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Console.WriteLine($"  [ERR] {role}: {ex.Message}");
        }
    }

    Console.WriteLine($"Exported {exported}/{map.Roles.Count} roles to {outDir}");
    return 0;
}

static int RunExport(UnityGameData gameData, string outDir, string? filter)
{
    Directory.CreateDirectory(outDir);
    Regex? regex = null;
    if (!string.IsNullOrEmpty(filter))
    {
        try
        {
            regex = new Regex(filter, RegexOptions.IgnoreCase | RegexOptions.Compiled);
        }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine($"Invalid filter regex: {ex.Message}");
            return 1;
        }
    }

    IReadOnlyList<GameAssetKind> kinds =
    [
        GameAssetKind.Sprite,
        GameAssetKind.Texture2D,
        GameAssetKind.Font,
    ];

    int exported = 0;
    int skipped = 0;
    foreach (GameAssetKind kind in kinds)
    {
        foreach (GameAssetInfo asset in gameData.EnumerateAssets(kind))
        {
            if (regex != null && !regex.IsMatch(asset.Name))
            {
                continue;
            }

            string baseName = GameAssetNaming.SanitizeFileName(asset.Name);
            if (string.IsNullOrEmpty(baseName))
            {
                baseName = "asset";
            }

            try
            {
                switch (kind)
                {
                    case GameAssetKind.Sprite:
                    case GameAssetKind.Texture2D:
                        byte[]? png = kind == GameAssetKind.Sprite
                            ? gameData.ReadSpritePng(asset)
                            : gameData.ReadTexturePng(asset);
                        if (png == null)
                        {
                            skipped++;
                            continue;
                        }

                        WriteUnique(Path.Combine(outDir, baseName + ".png"), png);
                        exported++;
                        break;
                    case GameAssetKind.Font:
                        byte[]? fontData = gameData.ReadFontData(asset);
                        if (fontData == null || fontData.Length == 0)
                        {
                            skipped++;
                            continue;
                        }

                        string ext = GameAssetNaming.DetectFontExtension(fontData);
                        WriteUnique(Path.Combine(outDir, baseName + ext), fontData);
                        exported++;
                        break;
                }
            }
            catch (IOException)
            {
                skipped++;
            }
        }
    }

    Console.WriteLine($"Exported {exported} assets to {outDir} (skipped {skipped})");
    return 0;
}

static void WriteUnique(string path, byte[] data)
{
    string finalPath = path;
    int counter = 1;
    while (File.Exists(finalPath))
    {
        finalPath = Path.Combine(
            Path.GetDirectoryName(path)!,
            $"{Path.GetFileNameWithoutExtension(path)}_{counter}{Path.GetExtension(path)}");
        counter++;
    }

    File.WriteAllBytes(finalPath, data);
}

static string Escape(string text) => text.Replace("|", "\\|");

static string Num(float value) => value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
