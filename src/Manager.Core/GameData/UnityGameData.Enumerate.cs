using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace Manager.Core.GameData;

public sealed partial class UnityGameData
{
    internal readonly record struct SpriteRenderData(
        string? TextureSource,
        long? TexturePathId,
        GameAssetRect SpriteRect,
        GameAssetRect? TextureRect,
        float OffsetX,
        float OffsetY,
        uint SettingsRaw);

    public IReadOnlyList<GameAssetInfo> EnumerateAssets(GameAssetKind? kind = null) =>
        EnumerateAssetsLazy(kind).ToList();

    public IEnumerable<GameAssetInfo> EnumerateAssetsLazy(GameAssetKind? kind = null)
    {
        EnsureNotDisposed();
        foreach (SourceEntry source in _sourcesByName.Values)
        {
            foreach (AssetFileInfo info in source.Instance.file.AssetInfos)
            {
                GameAssetKind? assetKind = MapAssetKind(info.TypeId, source.DisplayName);
                if (assetKind == null)
                {
                    continue;
                }

                if (kind != null && assetKind != kind)
                {
                    continue;
                }

                GameAssetInfo? assetInfo = TryReadAssetInfo(source, info, assetKind.Value);
                if (assetInfo != null)
                {
                    yield return assetInfo;
                }
            }
        }
    }

    public Task<IReadOnlyList<GameAssetInfo>> EnumerateAssetsAsync(
        GameAssetKind? kind = null,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => EnumerateAssets(kind), cancellationToken);

    private static GameAssetKind? MapAssetKind(int typeId, string sourceDisplayName) => typeId switch
    {
        SpriteTypeId => GameAssetKind.Sprite,
        Texture2DTypeId => GameAssetKind.Texture2D,
        FontTypeId => GameAssetKind.Font,
        MonoBehaviourTypeId => IsFontRelatedSource(sourceDisplayName) ? GameAssetKind.TextMeshProFont : null,
        _ => null,
    };

    private static bool IsFontRelatedSource(string sourceDisplayName) =>
        sourceDisplayName.Contains("font", StringComparison.OrdinalIgnoreCase);

    private GameAssetInfo? TryReadAssetInfo(SourceEntry source, AssetFileInfo info, GameAssetKind kind)
    {
        AssetTypeValueField? baseField = GetBaseFieldSafe(source.Instance, info);
        if (baseField == null)
        {
            return null;
        }

        return kind switch
        {
            GameAssetKind.Sprite => ReadSpriteInfo(source, info, baseField),
            GameAssetKind.Texture2D => ReadTextureInfo(source, info, baseField),
            GameAssetKind.Font => ReadFontInfo(source, info, baseField),
            GameAssetKind.TextMeshProFont => ReadTmpFontInfo(source, info, baseField),
            _ => null,
        };
    }

    private GameAssetInfo? ReadSpriteInfo(SourceEntry source, AssetFileInfo info, AssetTypeValueField baseField)
    {
        string? name = ReadString(baseField, "m_Name");
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        SpriteRenderData render = ResolveSpriteRenderData(source.Instance, baseField);
        GameAssetRect? rect = render.SpriteRect.Width > 0 || render.SpriteRect.Height > 0 ? render.SpriteRect : null;
        GameAssetBorder? border = ReadBorder(baseField["m_Border"]);

        int width = rect.HasValue ? (int)Math.Floor(rect.Value.Width) : 0;
        int height = rect.HasValue ? (int)Math.Floor(rect.Value.Height) : 0;

        return new GameAssetInfo
        {
            SourceFile = source.DisplayName,
            PathId = info.PathId,
            Kind = GameAssetKind.Sprite,
            Name = name,
            Width = width,
            Height = height,
            Rect = rect,
            RenderRect = render.TextureRect,
            Border = border,
            TextureSourceFile = render.TextureSource,
            TexturePathId = render.TexturePathId,
        };
    }

    private SpriteRenderData ResolveSpriteRenderData(AssetsFileInstance spriteInstance, AssetTypeValueField baseField)
    {
        GameAssetRect spriteRect = ReadRect(baseField["m_Rect"]) ?? default;
        uint settingsRaw = ReadUInt(baseField["m_RD.settingsRaw"]);
        GameAssetRect? textureRect = ReadRect(baseField["m_RD.textureRect"]);
        (float offsetX, float offsetY) = ReadVector2(baseField["m_RD.textureRectOffset"]);
        (string? textureSource, long? texturePathId) = ResolveTextureReference(spriteInstance, baseField);

        if (textureSource == null && HasSpriteAtlas(baseField))
        {
            AtlasRenderData? atlas = ResolveAtlasRenderData(spriteInstance, baseField);
            if (atlas != null)
            {
                textureSource = atlas.TextureSource;
                texturePathId = atlas.TexturePathId;
                textureRect = atlas.TextureRect;
                offsetX = atlas.OffsetX;
                offsetY = atlas.OffsetY;
                settingsRaw = atlas.SettingsRaw;
            }
        }

        return new SpriteRenderData(textureSource, texturePathId, spriteRect, textureRect, offsetX, offsetY, settingsRaw);
    }

    private static bool HasSpriteAtlas(AssetTypeValueField baseField)
    {
        try
        {
            AssetTypeValueField atlas = baseField["m_SpriteAtlas"];
            if (atlas.IsDummy)
            {
                return false;
            }

            AssetTypeValueField path = atlas["m_PathID"];
            return !path.IsDummy && path.AsLong != 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    private sealed record AtlasRenderData(
        string TextureSource,
        long TexturePathId,
        GameAssetRect? TextureRect,
        float OffsetX,
        float OffsetY,
        uint SettingsRaw);

    private AtlasRenderData? ResolveAtlasRenderData(AssetsFileInstance spriteInstance, AssetTypeValueField baseField)
    {
        try
        {
            AssetTypeValueField atlasField = baseField["m_SpriteAtlas"];
            AssetExternal external = _assetsManager.GetExtAsset(spriteInstance, atlasField, onlyGetInfo: true);
            if (external.file == null || external.info == null)
            {
                return null;
            }

            AssetTypeValueField? atlasBase = GetBaseFieldSafe(external.file, external.info);
            if (atlasBase == null)
            {
                return null;
            }

            AssetTypeValueField map = atlasBase["m_RenderDataMap"];
            if (map.IsDummy || map.Children.Count == 0)
            {
                return null;
            }

            long spriteKeyPathId = ReadNestedPathId(baseField["m_RenderDataKey"]);
            foreach (AssetTypeValueField entry in map.Children)
            {
                if (entry.Children.Count < 2)
                {
                    continue;
                }

                long entryKeyPathId = ReadNestedPathId(entry["m_RenderDataKey"]);
                if (spriteKeyPathId != 0 && entryKeyPathId != spriteKeyPathId)
                {
                    continue;
                }

                AssetTypeValueField data = entry["m_RenderData"];
                (string? texSource, long? texPathId) = ResolveTextureRefField(spriteInstance, data["texture"]);
                if (texSource == null || texPathId == null)
                {
                    continue;
                }

                (float atlasOffsetX, float atlasOffsetY) = ReadVector2(data["textureRectOffset"]);
                return new AtlasRenderData(
                    texSource,
                    texPathId.Value,
                    ReadRect(data["textureRect"]),
                    atlasOffsetX,
                    atlasOffsetY,
                    ReadUInt(data["settingsRaw"]));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
        }

        return null;
    }

    private static long ReadNestedPathId(AssetTypeValueField field)
    {
        if (field.IsDummy)
        {
            return 0;
        }

        foreach (string name in new[] { "m_PathID", "PathID", "m_FileID", "FileID" })
        {
            try
            {
                AssetTypeValueField child = field[name];
                if (!child.IsDummy)
                {
                    return child.AsLong;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
            }
        }

        return 0;
    }

    private GameAssetInfo? ReadTextureInfo(SourceEntry source, AssetFileInfo info, AssetTypeValueField baseField)
    {
        string? name = ReadString(baseField, "m_Name");
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        int width = ReadInt(baseField["m_Width"]);
        int height = ReadInt(baseField["m_Height"]);

        return new GameAssetInfo
        {
            SourceFile = source.DisplayName,
            PathId = info.PathId,
            Kind = GameAssetKind.Texture2D,
            Name = name,
            Width = width,
            Height = height,
        };
    }

    private GameAssetInfo? ReadFontInfo(SourceEntry source, AssetFileInfo info, AssetTypeValueField baseField)
    {
        string? name = ReadString(baseField, "m_Name");
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        return new GameAssetInfo
        {
            SourceFile = source.DisplayName,
            PathId = info.PathId,
            Kind = GameAssetKind.Font,
            Name = name,
        };
    }

    private GameAssetInfo? ReadTmpFontInfo(SourceEntry source, AssetFileInfo info, AssetTypeValueField baseField)
    {
        string? name = ReadString(baseField, "m_Name");
        if (string.IsNullOrEmpty(name) || !LooksLikeFontName(name))
        {
            return null;
        }

        return new GameAssetInfo
        {
            SourceFile = source.DisplayName,
            PathId = info.PathId,
            Kind = GameAssetKind.TextMeshProFont,
            Name = name,
        };
    }

    private static bool LooksLikeFontName(string name) =>
        name.Contains("SDF", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("font", StringComparison.OrdinalIgnoreCase);

    private (string? Source, long? PathId) ResolveTextureReference(AssetsFileInstance spriteInstance, AssetTypeValueField baseField) =>
        ResolveTextureRefField(spriteInstance, baseField["m_RD.texture"]);

    private (string? Source, long? PathId) ResolveTextureRefField(AssetsFileInstance spriteInstance, AssetTypeValueField textureField)
    {
        try
        {
            if (textureField.IsDummy)
            {
                return (null, null);
            }

            AssetTypeValueField pathField = textureField["m_PathID"];
            if (pathField.IsDummy || pathField.AsLong == 0)
            {
                return (null, null);
            }

            AssetExternal external = _assetsManager.GetExtAsset(spriteInstance, textureField, onlyGetInfo: true);
            if (external.file != null && external.info != null)
            {
                return (GetDisplayName(external.file), external.info.PathId);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
        }

        return (null, null);
    }

    private static string? ReadString(AssetTypeValueField field, string name)
    {
        AssetTypeValueField child = field[name];
        return child.IsDummy ? null : child.AsString;
    }

    private static int ReadInt(AssetTypeValueField field) => field.IsDummy ? 0 : field.AsInt;

    private static uint ReadUInt(AssetTypeValueField field) => field.IsDummy ? 0u : field.AsUInt;

    private static (float X, float Y) ReadVector2(AssetTypeValueField field)
    {
        if (field.IsDummy)
        {
            return (0f, 0f);
        }

        return (ReadFloat(field["x"]), ReadFloat(field["y"]));
    }

    private static GameAssetRect? ReadRect(AssetTypeValueField field)
    {
        if (field.IsDummy)
        {
            return null;
        }

        return new GameAssetRect(
            ReadFloat(field["x"]),
            ReadFloat(field["y"]),
            ReadFloat(field["width"]),
            ReadFloat(field["height"]));
    }

    private static GameAssetBorder? ReadBorder(AssetTypeValueField field)
    {
        if (field.IsDummy)
        {
            return null;
        }

        return new GameAssetBorder(
            ReadFloat(field["x"]),
            ReadFloat(field["y"]),
            ReadFloat(field["z"]),
            ReadFloat(field["w"]));
    }

    private static float ReadFloat(AssetTypeValueField field) => field.IsDummy ? 0f : field.AsFloat;
}