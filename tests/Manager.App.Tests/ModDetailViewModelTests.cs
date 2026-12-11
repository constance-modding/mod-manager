using Manager.App.Services;
using Manager.App.ViewModels;
using ModDb.Models;

namespace Manager.App.Tests;

public class ModDetailViewModelTests
{
    private const string FallbackReadme = "readme text";

    private static DatabaseMod Mod() => new()
    {
        Id = "test.mod",
        Name = "Test",
        Author = "test",
        Repo = "https://example.invalid/test.mod",
        Versions =
        [
            new DatabaseModVersion
            {
                Version = "1.0.0",
                Url = "https://example.invalid/test.mod-1.0.0.zip",
                Sha256 = new string('0', 64),
                Size = 10,
            },
        ],
    };

    private static ModMeta Meta(string? description = null, string? summary = null) => new()
    {
        Id = "test.mod",
        Summary = summary,
        DescriptionMarkdown = description,
        PageUrl = "https://example.invalid/mods/test.mod",
        Rating = new ModRating { Average = 4.25, Count = 8 },
    };

    [Fact]
    public async Task MetaDescriptionWinsOverReadme()
    {
        var readme = new StubReadme(FallbackReadme);
        var detail = new ModDetailViewModel(Mod(), readme, Meta("**Bold** [link](https://x.y)"));

        await detail.LoadReadmeAsync();

        Assert.Equal("Bold link", detail.ReadmeText);
        Assert.Equal(0, readme.Calls);
        Assert.Equal("Description", detail.DescriptionTitle);
    }

    [Fact]
    public async Task ReadmeUsedWithoutMetaDescription()
    {
        var detail = new ModDetailViewModel(Mod(), new StubReadme(FallbackReadme), Meta(description: "  "));

        await detail.LoadReadmeAsync();

        Assert.Equal(FallbackReadme, detail.ReadmeText);
        Assert.Equal("README", detail.DescriptionTitle);
    }

    [Fact]
    public async Task MissingReadmeShowsPlaceholder()
    {
        var detail = new ModDetailViewModel(Mod(), new StubReadme(null));

        await detail.LoadReadmeAsync();

        Assert.Equal("No README could be fetched for this mod.", detail.ReadmeText);
    }

    [Fact]
    public void SummaryAndRatingComeFromMeta()
    {
        var detail = new ModDetailViewModel(Mod(), new StubReadme(null), Meta(summary: " Short. "));

        Assert.Equal("Short.", detail.Summary);
        Assert.True(detail.HasRating);
        Assert.EndsWith("4.3 (8)", detail.RatingText, StringComparison.Ordinal);
        Assert.True(detail.HasPage);
    }

    [Fact]
    public void WebsiteButtonsOpenThePage()
    {
        var dialogs = new FakeDialogs();
        var detail = new ModDetailViewModel(Mod(), new StubReadme(null), Meta(), false, null, dialogs);

        detail.OpenWebsiteCommand.Execute(null);
        detail.OpenCommentsCommand.Execute(null);

        Assert.Equal(
            ["https://example.invalid/mods/test.mod", "https://example.invalid/mods/test.mod#comments"],
            dialogs.OpenedUrls);
    }

    [Fact]
    public async Task ApplyMetaLateReplacesReadme()
    {
        var detail = new ModDetailViewModel(Mod(), new StubReadme(FallbackReadme));
        await detail.LoadReadmeAsync();

        detail.ApplyMeta(Meta("From the site"), false);

        Assert.Equal("From the site", detail.ReadmeText);
    }

    private sealed class StubReadme(string? text) : IReadmeService
    {
        public int Calls { get; private set; }

        public Task<string?> FetchAsync(string? repo, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(text);
        }
    }
}
