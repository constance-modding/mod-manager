using Manager.Core.GameData;

namespace Manager.Core.Tests;

public class TpkProviderTests
{
    [Fact]
    public async Task ReturnsExistingTpkWithoutDownloading()
    {
        using TempDir temp = new();
        string tpkPath = Path.Combine(temp.Path, TpkProvider.TpkFileName);
        await File.WriteAllBytesAsync(tpkPath, new byte[] { 1, 2, 3 });

        string? result = await TpkProvider.EnsureTpkAsync(temp.Path);

        Assert.Equal(tpkPath, result);
    }

    [Fact]
    public async Task ReturnsNullWhenCacheDirectoryIsUnusable()
    {
        using TempDir temp = new();
        string blocker = Path.Combine(temp.Path, "blocker");
        await File.WriteAllBytesAsync(blocker, Array.Empty<byte>());

        string? result = await TpkProvider.EnsureTpkAsync(Path.Combine(blocker, "sub"));

        Assert.Null(result);
    }

    [Fact]
    public async Task CancellationPropagatesInsteadOfReturningNull()
    {
        using TempDir temp = new();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => TpkProvider.EnsureTpkAsync(temp.Path, cts.Token));
    }
}
