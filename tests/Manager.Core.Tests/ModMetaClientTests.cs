using System.Net;
using System.Text;
using ModDb.Models;

namespace Manager.Core.Tests;

public class ModMetaClientTests : IDisposable
{
    private const string Url = "https://example.invalid/api/v1/meta.json";

    private readonly TempDir _temp = new();
    private readonly AppPaths _paths;

    public ModMetaClientTests()
    {
        _paths = new AppPaths(System.IO.Path.Combine(_temp.Path, "data"));
        _paths.EnsureDirectories();
    }

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task NotModifiedUsesCacheAndSendsEtag()
    {
        int requestCount = 0;
        StubHandler handler = new(_ =>
        {
            requestCount++;
            return requestCount == 1 ? OkResponse(MetaJson()) : new HttpResponseMessage(HttpStatusCode.NotModified);
        });
        using HttpClient http = new(handler);
        ModMetaClient client = new(http, _paths);

        ModMetaIndex? first = await client.LoadAsync(Url);
        ModMetaIndex? second = await client.LoadAsync(Url);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal("A summary", second!.Mods["test.mod"].Summary);
        Assert.Contains("meta-etag", handler.IfNoneMatchValues[1]!, StringComparison.Ordinal);
        Assert.False(client.IsLocal);
    }

    [Fact]
    public async Task NetworkFailureFallsBackToCache()
    {
        int requestCount = 0;
        StubHandler handler = new(_ =>
        {
            requestCount++;
            if (requestCount == 1)
            {
                return OkResponse(MetaJson());
            }

            throw new HttpRequestException("offline");
        });
        using HttpClient http = new(handler);
        ModMetaClient client = new(http, _paths);

        Assert.NotNull(await client.LoadAsync(Url));
        ModMetaIndex? result = await client.LoadAsync(Url);

        Assert.NotNull(result);
        Assert.Equal(4.5, result!.Mods["test.mod"].Rating.Average);
    }

    [Fact]
    public async Task FailureWithoutCacheReturnsNull()
    {
        using HttpClient http = new(new StubHandler(_ => throw new HttpRequestException("offline")));
        ModMetaClient client = new(http, _paths);

        Assert.Null(await client.LoadAsync(Url));
        Assert.Null(client.Current);
    }

    [Fact]
    public async Task ServerErrorFallsBackToCache()
    {
        int requestCount = 0;
        StubHandler handler = new(_ => ++requestCount == 1
            ? OkResponse(MetaJson())
            : new HttpResponseMessage(HttpStatusCode.InternalServerError));
        using HttpClient http = new(handler);
        ModMetaClient client = new(http, _paths);

        await client.LoadAsync(Url);

        Assert.NotNull(await client.LoadAsync(Url));
    }

    [Fact]
    public async Task NullOrEmptyUrlDisablesTheFeature()
    {
        StubHandler handler = new(_ => throw new InvalidOperationException("must not be called"));
        using HttpClient http = new(handler);
        ModMetaClient client = new(http, _paths);

        Assert.Null(await client.LoadAsync(null));
        Assert.Null(await client.LoadAsync("  "));
        Assert.Empty(handler.IfNoneMatchValues);
    }

    [Fact]
    public async Task LocalFileIsReadDirectly()
    {
        string path = System.IO.Path.Combine(_temp.Path, "meta.json");
        File.WriteAllText(path, MetaJson());
        using HttpClient http = new(new StubHandler(_ => throw new InvalidOperationException("no network")));
        ModMetaClient client = new(http, _paths);

        ModMetaIndex? result = await client.LoadAsync(path);

        Assert.NotNull(result);
        Assert.True(client.IsLocal);
    }

    [Fact]
    public async Task RelativeUrlsAreResolvedAgainstTheMetaUrl()
    {
        string json = ModDbJson.SerializeModMetaIndex(new ModMetaIndex
        {
            Mods = new Dictionary<string, ModMeta>
            {
                ["test.mod"] = new()
                {
                    Id = "test.mod",
                    PageUrl = "/mods/test.mod",
                    Banner = new ModMetaImage { Url = "/media/b.png", ThumbUrl = "/media/bt.png" },
                },
            },
        });
        using HttpClient http = new(new StubHandler(_ => OkResponse(json)));
        ModMetaClient client = new(http, _paths);

        ModMeta meta = (await client.LoadAsync(Url))!.Mods["test.mod"];

        Assert.Equal("https://example.invalid/mods/test.mod", meta.PageUrl);
        Assert.Equal("https://example.invalid/media/b.png", meta.Banner!.Url);
    }

    [Fact]
    public async Task OversizedResponseIsIgnored()
    {
        using HttpClient http = new(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(new string(' ', 17 * 1024 * 1024)),
        }));
        ModMetaClient client = new(http, _paths);

        Assert.Null(await client.LoadAsync(Url));
    }

    [Theory]
    [InlineData("constance.itsthesky.net/api/v1/meta.json", "https://constance.itsthesky.net/api/v1/meta.json")]
    [InlineData("https://a.example/m.json", "https://a.example/m.json")]
    [InlineData("meta.json", "meta.json")]
    [InlineData("relative/dir/meta.json", "relative/dir/meta.json")]
    public void NormalizeUrlPrefixesHttpsOnlyForHostLikeValues(string input, string expected) =>
        Assert.Equal(expected, ModMetaClient.NormalizeUrl(input));

    private static HttpResponseMessage OkResponse(string json)
    {
        HttpResponseMessage response = new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        response.Headers.TryAddWithoutValidation("ETag", "\"meta-etag\"");
        return response;
    }

    private static string MetaJson() =>
        ModDbJson.SerializeModMetaIndex(new ModMetaIndex
        {
            Mods = new Dictionary<string, ModMeta>
            {
                ["test.mod"] = new()
                {
                    Id = "test.mod",
                    Summary = "A summary",
                    PageUrl = "https://example.invalid/mods/test.mod",
                    Rating = new ModRating { Average = 4.5, Count = 3 },
                },
            },
        });

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;

        public List<string?> IfNoneMatchValues { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            IfNoneMatchValues.Add(
                request.Headers.TryGetValues("If-None-Match", out IEnumerable<string>? values)
                    ? string.Join(",", values)
                    : null);
            return Task.FromResult(_responder(request));
        }
    }
}
