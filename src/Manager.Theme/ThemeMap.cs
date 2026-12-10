using System.Text.Json;
using System.Text.Json.Serialization;

namespace Manager.Theme;

public sealed class ThemeMap
{
    public int Version { get; set; } = 1;

    public Dictionary<string, ThemeRoleEntry> Roles { get; set; } = new(StringComparer.Ordinal);

    public string? SourceJson { get; private set; }

    public ThemeRoleEntry? this[string role] => Roles.TryGetValue(role, out ThemeRoleEntry? entry) ? entry : null;

    public static ThemeMap FromJson(string json)
    {
        ThemeMap? map = JsonSerializer.Deserialize<ThemeMap>(json, SerializerOptions);
        map ??= new ThemeMap();
        map.SourceJson = json;
        return map;
    }

    public static ThemeMap LoadFromEmbeddedResource()
    {
        string resourceName = "theme-map.json";
        if (typeof(ThemeMap).Assembly.GetManifestResourceStream(resourceName) == null)
        {
            resourceName = typeof(ThemeMap).Assembly.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith("theme-map.json", StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("theme-map.json embedded resource not found.");
        }

        using Stream stream = typeof(ThemeMap).Assembly.GetManifestResourceStream(resourceName)!;
        using var reader = new StreamReader(stream);
        return FromJson(reader.ReadToEnd());
    }

    public static ThemeMap LoadFromFile(string path)
    {
        using FileStream stream = File.OpenRead(path);
        using var reader = new StreamReader(stream);
        return FromJson(reader.ReadToEnd());
    }

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };
}

public sealed class ThemeRoleEntry
{
    public string Name { get; set; } = string.Empty;

    public string Kind { get; set; } = "sprite";

    public ThemeAssetKind AssetKind => Kind.Trim().ToLowerInvariant() switch
    {
        "font" => ThemeAssetKind.Font,
        "texture" => ThemeAssetKind.Texture,
        _ => ThemeAssetKind.Sprite,
    };

    public string? Source { get; set; }

    public long? PathId { get; set; }

    [JsonPropertyName("borderOverride")]
    public float[]? BorderOverride { get; set; }

    public Manager.Core.GameData.GameAssetBorder? GetBorder()
    {
        if (BorderOverride is { Length: 4 })
        {
            return new Manager.Core.GameData.GameAssetBorder(BorderOverride[0], BorderOverride[1], BorderOverride[2], BorderOverride[3]);
        }

        return null;
    }
}

public enum ThemeAssetKind
{
    Sprite,
    Texture,
    Font,
}