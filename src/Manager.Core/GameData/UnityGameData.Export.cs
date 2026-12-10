using AssetsTools.NET;
using AssetsTools.NET.Extra;
using AssetsTools.NET.Texture;

namespace Manager.Core.GameData;

public sealed partial class UnityGameData
{
    public byte[]? ReadTexturePng(GameAssetInfo texture)
    {
        EnsureNotDisposed();
        if (texture.Kind != GameAssetKind.Texture2D)
        {
            return null;
        }

        (SourceEntry Source, AssetFileInfo Info)? found = FindAsset(texture.SourceFile, texture.PathId);
        if (found == null)
        {
            return null;
        }

        AssetTypeValueField? baseField = GetBaseFieldSafe(found.Value.Source.Instance, found.Value.Info);
        if (baseField == null)
        {
            return null;
        }

        try
        {
            TextureFile textureFile = TextureFile.ReadTextureFile(baseField);
            textureFile.FillPictureData(found.Value.Source.Instance);
            if (textureFile.pictureData == null || textureFile.pictureData.Length == 0)
            {
                return null;
            }

            using var stream = new MemoryStream();
            bool ok = textureFile.DecodeTextureImage(textureFile.pictureData, stream, ImageExportType.Png);
            return ok ? stream.ToArray() : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    public byte[]? ReadSpritePng(GameAssetInfo sprite)
    {
        EnsureNotDisposed();
        if (sprite.Kind != GameAssetKind.Sprite)
        {
            return null;
        }

        (SourceEntry Source, AssetFileInfo Info)? found = FindAsset(sprite.SourceFile, sprite.PathId);
        if (found == null)
        {
            return null;
        }

        AssetTypeValueField? baseField = GetBaseFieldSafe(found.Value.Source.Instance, found.Value.Info);
        if (baseField == null)
        {
            return null;
        }

        try
        {
            SpriteRenderData render = ResolveSpriteRenderData(found.Value.Source.Instance, baseField);
            string? textureSource = render.TextureSource;
            long? texturePathId = render.TexturePathId;
            if (textureSource == null || texturePathId == null)
            {
                return null;
            }

            DecodedTexture? decoded = GetDecodedTexture(textureSource, texturePathId.Value);
            if (decoded == null)
            {
                return null;
            }

            return CropSprite(decoded, render);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    public byte[]? ReadFontData(GameAssetInfo font)
    {
        EnsureNotDisposed();
        if (font.Kind != GameAssetKind.Font)
        {
            return null;
        }

        (SourceEntry Source, AssetFileInfo Info)? found = FindAsset(font.SourceFile, font.PathId);
        if (found == null)
        {
            return null;
        }

        AssetTypeValueField? baseField = GetBaseFieldSafe(found.Value.Source.Instance, found.Value.Info);
        if (baseField == null)
        {
            return null;
        }

        try
        {
            return ReadFontDataBytes(baseField["m_FontData"]);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    private static byte[]? ReadFontDataBytes(AssetTypeValueField fontData)
    {
        if (fontData.IsDummy)
        {
            return null;
        }

        if (fontData.Value != null && fontData.Value.ValueType == AssetValueType.ByteArray)
        {
            try
            {
                byte[] direct = fontData.AsByteArray;
                if (direct != null && direct.Length > 0)
                {
                    return direct;
                }
            }
            catch (Exception ex) when (ex is InvalidCastException or InvalidOperationException or ArgumentException or OverflowException or NullReferenceException)
            {
            }
        }

        AssetTypeValueField arrayField = ResolveElementArray(fontData);
        if (arrayField.Children.Count == 0)
        {
            return null;
        }

        var bytes = new byte[arrayField.Children.Count];
        for (int i = 0; i < bytes.Length; i++)
        {
            bytes[i] = ReadNumericAsByte(arrayField.Children[i]);
        }

        return bytes.Length > 0 ? bytes : null;
    }

    private static AssetTypeValueField ResolveElementArray(AssetTypeValueField fontData)
    {
        // Unity 6 stores m_FontData as a 'vector' wrapper (no value, one 'Array' child).
        // Older layouts store the array directly. Descend one level when wrapped.
        if (fontData.Value == null && fontData.Children.Count == 1)
        {
            AssetTypeValueField child = fontData.Children[0];
            if (child.Children.Count > 1 || child.TemplateField.Type == "Array")
            {
                return child;
            }
        }

        return fontData;
    }

    private static byte ReadNumericAsByte(AssetTypeValueField field)
    {
        if (field.Value == null)
        {
            return 0;
        }

        return field.Value.ValueType switch
        {
            AssetValueType.Int8 => unchecked((byte)field.AsSByte),
            AssetValueType.UInt8 => field.AsByte,
            AssetValueType.Int16 => unchecked((byte)field.AsShort),
            AssetValueType.UInt16 => unchecked((byte)field.AsUShort),
            AssetValueType.Int32 => unchecked((byte)field.AsInt),
            AssetValueType.UInt32 => unchecked((byte)field.AsUInt),
            _ => unchecked((byte)field.AsInt),
        };
    }

    private DecodedTexture? GetDecodedTexture(string source, long pathId)
    {
        var key = new TextureCacheKey(source, pathId);
        if (_decodedTextureKey == key && _decodedTexture != null)
        {
            return _decodedTexture;
        }

        (SourceEntry Source, AssetFileInfo Info)? found = FindAsset(source, pathId);
        if (found == null)
        {
            return null;
        }

        AssetTypeValueField? baseField = GetBaseFieldSafe(found.Value.Source.Instance, found.Value.Info);
        if (baseField == null)
        {
            return null;
        }

        try
        {
            TextureFile textureFile = TextureFile.ReadTextureFile(baseField);
            textureFile.FillPictureData(found.Value.Source.Instance);
            if (textureFile.pictureData == null || textureFile.pictureData.Length == 0)
            {
                return null;
            }

            byte[] rgba = textureFile.DecodeTextureRaw(textureFile.pictureData, useBgra: false);
            if (rgba == null || textureFile.m_Width <= 0 || textureFile.m_Height <= 0)
            {
                return null;
            }

            var decoded = new DecodedTexture(rgba, textureFile.m_Width, textureFile.m_Height);
            _decodedTextureKey = key;
            _decodedTexture = decoded;
            return decoded;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    private static byte[]? CropSprite(DecodedTexture decoded, SpriteRenderData render)
    {
        GameAssetRect spriteRect = render.SpriteRect;
        int canvasWidth = (int)Math.Ceiling(spriteRect.Width);
        int canvasHeight = (int)Math.Ceiling(spriteRect.Height);
        if (canvasWidth <= 0 || canvasHeight <= 0)
        {
            return null;
        }

        bool packed = (render.SettingsRaw & 1) != 0;
        int rotation = (int)((render.SettingsRaw >> 2) & 0xF);

        if (!packed)
        {
            (byte[]? rgba, int w, int h) = CropRegionTopDown(decoded, spriteRect);
            if (rgba == null)
            {
                return null;
            }

            return EncodePng(rgba, w, h);
        }

        GameAssetRect? textureRect = render.TextureRect;
        if (textureRect == null)
        {
            return null;
        }

        (byte[]? crop, int cropW, int cropH) = CropRegionTopDown(decoded, textureRect.Value);
        if (crop == null)
        {
            return null;
        }

        byte[] rotated = ApplyRotation(crop, cropW, cropH, rotation);
        (int rotW, int rotH) = RotatedSize(cropW, cropH, rotation);

        var canvas = new byte[canvasWidth * canvasHeight * 4];
        int destX = (int)Math.Floor(render.OffsetX);
        int destY = canvasHeight - (int)Math.Floor(render.OffsetY) - rotH;
        Blit(canvas, canvasWidth, canvasHeight, rotated, rotW, rotH, destX, destY);
        return EncodePng(canvas, canvasWidth, canvasHeight);
    }

    private static (byte[]? Rgba, int Width, int Height) CropRegionTopDown(DecodedTexture decoded, GameAssetRect rect)
    {
        int textureWidth = decoded.Width;
        int textureHeight = decoded.Height;
        int x = (int)Math.Floor(rect.X);
        int y = (int)Math.Floor(rect.Y);
        int width = (int)Math.Ceiling(rect.Width);
        int height = (int)Math.Ceiling(rect.Height);

        if (x < 0)
        {
            width += x;
            x = 0;
        }

        if (y < 0)
        {
            height += y;
            y = 0;
        }

        if (x >= textureWidth || y >= textureHeight || width <= 0 || height <= 0)
        {
            return (null, 0, 0);
        }

        width = Math.Min(width, textureWidth - x);
        height = Math.Min(height, textureHeight - y);
        if (width <= 0 || height <= 0)
        {
            return (null, 0, 0);
        }

        var rgba = new byte[width * height * 4];
        for (int row = 0; row < height; row++)
        {
            int sourceRow = y + height - 1 - row;
            int sourceOffset = (sourceRow * textureWidth + x) * 4;
            int destinationOffset = row * width * 4;
            Array.Copy(decoded.RgbaBottomUp, sourceOffset, rgba, destinationOffset, width * 4);
        }

        return (rgba, width, height);
    }

    private static byte[] ApplyRotation(byte[] src, int width, int height, int rotation) => rotation switch
    {
        1 => FlipHorizontal(src, width, height),
        2 => FlipVertical(src, width, height),
        3 => Rotate180(src, width, height),
        4 => Rotate90CounterClockwise(src, width, height),
        _ => src,
    };

    private static (int Width, int Height) RotatedSize(int width, int height, int rotation) =>
        rotation is 4 ? (height, width) : (width, height);

    private static byte[] FlipHorizontal(byte[] src, int width, int height)
    {
        var dst = new byte[src.Length];
        for (int row = 0; row < height; row++)
        {
            for (int col = 0; col < width; col++)
            {
                CopyPixel(src, (row * width + col) * 4, dst, (row * width + (width - 1 - col)) * 4);
            }
        }

        return dst;
    }

    private static byte[] FlipVertical(byte[] src, int width, int height)
    {
        var dst = new byte[src.Length];
        for (int row = 0; row < height; row++)
        {
            for (int col = 0; col < width; col++)
            {
                CopyPixel(src, (row * width + col) * 4, dst, ((height - 1 - row) * width + col) * 4);
            }
        }

        return dst;
    }

    private static byte[] Rotate180(byte[] src, int width, int height)
    {
        var dst = new byte[src.Length];
        for (int row = 0; row < height; row++)
        {
            for (int col = 0; col < width; col++)
            {
                CopyPixel(src, (row * width + col) * 4, dst, ((height - 1 - row) * width + (width - 1 - col)) * 4);
            }
        }

        return dst;
    }

    private static byte[] Rotate90CounterClockwise(byte[] src, int width, int height)
    {
        var dst = new byte[width * height * 4];
        for (int row = 0; row < width; row++)
        {
            for (int col = 0; col < height; col++)
            {
                CopyPixel(src, (col * width + (width - 1 - row)) * 4, dst, (row * height + col) * 4);
            }
        }

        return dst;
    }

    private static void CopyPixel(byte[] src, int srcOffset, byte[] dst, int dstOffset)
    {
        dst[dstOffset] = src[srcOffset];
        dst[dstOffset + 1] = src[srcOffset + 1];
        dst[dstOffset + 2] = src[srcOffset + 2];
        dst[dstOffset + 3] = src[srcOffset + 3];
    }

    private static void Blit(byte[] canvas, int canvasWidth, int canvasHeight, byte[] src, int srcWidth, int srcHeight, int destX, int destY)
    {
        for (int row = 0; row < srcHeight; row++)
        {
            int canvasRow = destY + row;
            if (canvasRow < 0 || canvasRow >= canvasHeight)
            {
                continue;
            }

            for (int col = 0; col < srcWidth; col++)
            {
                int canvasCol = destX + col;
                if (canvasCol < 0 || canvasCol >= canvasWidth)
                {
                    continue;
                }

                CopyPixel(src, (row * srcWidth + col) * 4, canvas, (canvasRow * canvasWidth + canvasCol) * 4);
            }
        }
    }

    private static byte[]? EncodePng(byte[] rgba, int width, int height)
    {
        using var stream = new MemoryStream();
        TextureOperations.WriteRawImage(rgba, width, height, stream, ImageExportType.Png);
        return stream.ToArray();
    }
}