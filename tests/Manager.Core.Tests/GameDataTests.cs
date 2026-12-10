using System.Reflection;
using System.Text;
using Manager.Core.GameData;
using Manager.Theme;

namespace Manager.Core.Tests;

public class GameDataTests
{
    [GameFact]
    public void ReadsUnityVersion()
    {
        using TempDir temp = new();
        using UnityGameData data = UnityGameData.Open(GamePaths.GameDirectory, temp.Path, GamePaths.OnlyDataUnity3d);
        Assert.False(string.IsNullOrWhiteSpace(data.UnityVersion));
    }

    [GameFact]
    public void FindsAtLeastOneSprite()
    {
        using TempDir temp = new();
        GamePaths.PrepareTpk(temp.Path);
        ThemeMap map = ThemeMap.LoadFromEmbeddedResource();
        using UnityGameData data = UnityGameData.Open(
            GamePaths.GameDirectory, temp.Path, GamePaths.MapIncludeFilter(map));
        GameAssetInfo? first = data.EnumerateAssetsLazy(GameAssetKind.Sprite).FirstOrDefault();
        Assert.NotNull(first);
        Assert.False(string.IsNullOrEmpty(first!.Name));
    }

    [GameFact]
    public void ReadsGameVersion()
    {
        using TempDir temp = new();
        using UnityGameData data = UnityGameData.Open(GamePaths.GameDirectory, temp.Path, GamePaths.OnlyDataUnity3d);
        Manager.Core.GameData.GameVersionInfo? version = data.GameVersion;
        Assert.NotNull(version);
        Assert.False(string.IsNullOrWhiteSpace(version!.Raw));
        Assert.Matches(@"^\d+(\.\d+)*(\+\w+)?$", version.SemVer!);
    }

    [Theory]
    [InlineData("1.1.3.11845", "1.1.3+11845")]
    [InlineData("1.2.3", "1.2.3")]
    [InlineData("1.2", "1.2")]
    [InlineData("10", "10")]
    public void NormalizesVersionStrings(string raw, string expected) =>
        Assert.Equal(expected, Manager.Core.GameData.GameVersionInfo.Normalize(raw));

    [Fact]
    public void NormalizeReturnsNullForEmptyInput()
    {
        Assert.Null(Manager.Core.GameData.GameVersionInfo.Normalize(null));
        Assert.Null(Manager.Core.GameData.GameVersionInfo.Normalize(string.Empty));
        Assert.Null(Manager.Core.GameData.GameVersionInfo.Normalize("   "));
    }

    [Fact]
    public void FromRawKeepsRawValueAndAddsSemVer()
    {
        Manager.Core.GameData.GameVersionInfo? info = Manager.Core.GameData.GameVersionInfo.FromRaw("1.1.3.11845");
        Assert.NotNull(info);
        Assert.Equal("1.1.3.11845", info!.Raw);
        Assert.Equal("1.1.3+11845", info.SemVer);
        Assert.Null(Manager.Core.GameData.GameVersionInfo.FromRaw(null));
    }

    [Fact]
    public void ScanVersionStringFindsVersionAfterCompanyAndProduct()
    {
        byte[] data = new byte[31];
        WriteLengthString(data, 0, "0.1");
        WriteLengthString(data, 8, "0.2");
        WriteLengthString(data, 16, "1.1.3.11845");

        Assert.Equal("1.1.3.11845", ScanVersionString(data));
    }

    [Fact]
    public void ScanVersionStringReturnsNullForGarbage()
    {
        Assert.Null(ScanVersionString(new byte[64]));
        Assert.Null(ScanVersionString(Enumerable.Repeat((byte)'A', 64).ToArray()));
    }

    private static string? ScanVersionString(byte[] data)
    {
        MethodInfo scan = typeof(UnityGameData)
            .GetMethod("ScanVersionString", BindingFlags.NonPublic | BindingFlags.Static)!;
        return (string?)scan.Invoke(null, new object[] { data });
    }

    private static void WriteLengthString(byte[] data, int offset, string value)
    {
        Array.Copy(BitConverter.GetBytes(value.Length), 0, data, offset, 4);
        byte[] chars = Encoding.ASCII.GetBytes(value);
        Array.Copy(chars, 0, data, offset + 4, chars.Length);
    }
}
