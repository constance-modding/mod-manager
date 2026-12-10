namespace Manager.Core.GameData;

public readonly record struct GameAssetRect(float X, float Y, float Width, float Height);

public readonly record struct GameAssetBorder(float Left, float Bottom, float Right, float Top);

public sealed record GameAssetInfo
{
    public required string SourceFile { get; init; }

    public required long PathId { get; init; }

    public required GameAssetKind Kind { get; init; }

    public required string Name { get; init; }

    public int Width { get; init; }

    public int Height { get; init; }

    public GameAssetRect? Rect { get; init; }

    public GameAssetRect? RenderRect { get; init; }

    public GameAssetBorder? Border { get; init; }

    public string? TextureSourceFile { get; init; }

    public long? TexturePathId { get; init; }

    public long? DataSizeBytes { get; init; }

    public string DisplayName => Kind switch
    {
        GameAssetKind.Sprite or GameAssetKind.Texture2D when Width > 0 && Height > 0 => $"{Name} ({Width}x{Height})",
        _ => Name,
    };
}