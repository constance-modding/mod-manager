using System.IO.Compression;
using System.Reflection;
using System.Text;
using Manager.Core.GameData;

namespace Manager.Core.Tests;

public class SpriteCropTests
{
    [Fact]
    public void UnpackedSpriteCropsRectFromTexture()
    {
        byte[] texture = MakeTexture(4, 4);
        byte[]? png = Crop(texture, 4, 4, new GameAssetRect(1, 1, 2, 2), null, 0, 0, 0);

        Assert.NotNull(png);
        (int width, int height, byte[] rgba) = DecodePng(png!);
        Assert.Equal(2, width);
        Assert.Equal(2, height);

        // Output row 0 is the top of the region: texture bottom-up row y=2.
        Assert.Equal((50, 90), Pixel(rgba, 2, 0, 0));
        Assert.Equal((90, 90), Pixel(rgba, 2, 1, 0));
        Assert.Equal((50, 50), Pixel(rgba, 2, 0, 1));
        Assert.Equal((90, 50), Pixel(rgba, 2, 1, 1));
    }

    [Fact]
    public void PackedSpriteBlitsAtOffsetOntoCanvas()
    {
        byte[] texture = MakeTexture(4, 4);

        // Packed (settings bit 0), no rotation: crop the bottom-left 2x2 region
        // onto a 4x3 canvas at offset (1, 1), so destY = 3 - 1 - 2 = 0.
        byte[]? png = Crop(texture, 4, 4, new GameAssetRect(4, 3, 4, 3), new GameAssetRect(0, 0, 2, 2), 1, 1, 1);

        Assert.NotNull(png);
        (int width, int height, byte[] rgba) = DecodePng(png!);
        Assert.Equal(4, width);
        Assert.Equal(3, height);

        Assert.Equal((10, 50), Pixel(rgba, 4, 1, 0));
        Assert.Equal((50, 50), Pixel(rgba, 4, 2, 0));
        Assert.Equal((10, 10), Pixel(rgba, 4, 1, 1));
        Assert.Equal((50, 10), Pixel(rgba, 4, 2, 1));

        Assert.Equal((0, 0), Pixel(rgba, 4, 0, 0));
        Assert.Equal((0, 0), Pixel(rgba, 4, 3, 2));
    }

    [Fact]
    public void FractionalSpriteRectCropsToCeilSizes()
    {
        byte[] texture = MakeTexture(4, 4);
        byte[]? png = Crop(texture, 4, 4, new GameAssetRect(1.5f, 0.5f, 2.5f, 1.5f), null, 0, 0, 0);

        Assert.NotNull(png);
        (int width, int height, _) = DecodePng(png!);
        Assert.Equal(3, width);
        Assert.Equal(2, height);
    }

    [Fact]
    public void SpriteRectOutsideTextureReturnsNull()
    {
        byte[] texture = MakeTexture(4, 4);
        byte[]? png = Crop(texture, 4, 4, new GameAssetRect(10, 10, 2, 2), null, 0, 0, 0);
        Assert.Null(png);
    }

    private static byte[]? Crop(
        byte[] rgba,
        int width,
        int height,
        GameAssetRect spriteRect,
        GameAssetRect? textureRect,
        float offsetX,
        float offsetY,
        uint settingsRaw)
    {
        Type cropType = typeof(UnityGameData);
        MethodInfo crop = cropType.GetMethod("CropSprite", BindingFlags.NonPublic | BindingFlags.Static)!;
        Type decodedType = cropType.GetNestedType("DecodedTexture", BindingFlags.NonPublic)!;
        Type renderType = cropType.GetNestedType("SpriteRenderData", BindingFlags.NonPublic)!;

        object decoded = Activator.CreateInstance(decodedType, new object[] { rgba, width, height })!;
        object render = Activator.CreateInstance(
            renderType,
            new object?[] { null, null, spriteRect, textureRect, offsetX, offsetY, settingsRaw })!;

        return (byte[]?)crop.Invoke(null, new object?[] { decoded, render });
    }

    private static byte[] MakeTexture(int width, int height)
    {
        byte[] rgba = new byte[width * height * 4];
        for (int row = 0; row < height; row++)
        {
            for (int x = 0; x < width; x++)
            {
                int offset = (row * width + x) * 4;
                rgba[offset] = (byte)(10 + x * 40);
                rgba[offset + 1] = (byte)(10 + row * 40);
                rgba[offset + 2] = 0;
                rgba[offset + 3] = 255;
            }
        }

        return rgba;
    }

    private static (byte R, byte G) Pixel(byte[] rgba, int width, int x, int y)
    {
        int offset = (y * width + x) * 4;
        return (rgba[offset], rgba[offset + 1]);
    }

    private static (int Width, int Height, byte[] RgbaTopDown) DecodePng(byte[] png)
    {
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png.AsSpan(0, 8).ToArray());

        int pos = 8;
        int width = 0;
        int height = 0;
        byte bitDepth = 0;
        byte colorType = 0;
        using var idat = new MemoryStream();

        while (pos + 8 <= png.Length)
        {
            int length = ReadBigEndian(png, pos);
            string type = Encoding.ASCII.GetString(png, pos + 4, 4);
            if (type == "IHDR")
            {
                width = ReadBigEndian(png, pos + 8);
                height = ReadBigEndian(png, pos + 12);
                bitDepth = png[pos + 16];
                colorType = png[pos + 17];
            }
            else if (type == "IDAT")
            {
                idat.Write(png, pos + 8, length);
            }
            else if (type == "IEND")
            {
                break;
            }

            pos += 12 + length;
        }

        Assert.Equal(8, bitDepth);
        Assert.Equal(6, colorType);

        byte[] raw;
        using var zlib = new ZLibStream(new MemoryStream(idat.ToArray()), CompressionMode.Decompress);
        using var plain = new MemoryStream();
        zlib.CopyTo(plain);
        raw = plain.ToArray();

        int bytesPerPixel = 4;
        int stride = width * bytesPerPixel;
        var rows = new byte[height][];
        byte[] previous = new byte[stride];

        for (int y = 0; y < height; y++)
        {
            byte filter = raw[y * (stride + 1)];
            byte[] current = new byte[stride];
            Array.Copy(raw, y * (stride + 1) + 1, current, 0, stride);

            for (int i = 0; i < stride; i++)
            {
                int a = i >= bytesPerPixel ? current[i - bytesPerPixel] : 0;
                int b = previous[i];
                int c = i >= bytesPerPixel ? previous[i - bytesPerPixel] : 0;
                current[i] = filter switch
                {
                    0 => current[i],
                    1 => (byte)(current[i] + a),
                    2 => (byte)(current[i] + b),
                    3 => (byte)(current[i] + ((a + b) / 2)),
                    4 => (byte)(current[i] + Paeth(a, b, c)),
                    _ => throw new InvalidDataException($"Unknown PNG filter {filter}."),
                };
            }

            rows[y] = current;
            previous = current;
        }

        byte[] rgba = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            Array.Copy(rows[y], 0, rgba, y * stride, stride);
        }

        return (width, height, rgba);
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a);
        int pb = Math.Abs(p - b);
        int pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc)
        {
            return a;
        }

        return pb <= pc ? b : c;
    }

    private static int ReadBigEndian(byte[] data, int offset) =>
        (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];
}
