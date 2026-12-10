using System.Net;
using System.Text;
using ModDb.Models;

namespace Manager.Core.Tests;

public class ModIndexClientTests : IDisposable
{
    private readonly TempDir _temp = new();
    private readonly AppPaths _paths;

    public ModIndexClientTests()
    {
        _paths = new AppPaths(System.IO.Path.Combine(_temp.Path, "data"));
        _paths.EnsureDirectories();
    }

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task NetworkLoadWritesCache()
    {
        StubHandler handler = new(_ => OkResponse(DatabaseJson()));
        using HttpClient http = new(handler);
        ModIndexClient client = new(http, _paths);

        ModIndexLoadResult result = await client.LoadAsync("https://example.invalid/database.json");

        Assert.True(result.Success, result.Error);
        Assert.Equal(ModIndexSource.Network, result.Source);
        Assert.NotNull(result.Database);
        Assert.Null(result.Warning);
        Assert.False(result.IsLocal);
        Assert.True(File.Exists(System.IO.Path.Combine(_paths.DatabaseCacheDirectory, "database.json")));
        Assert.True(File.Exists(System.IO.Path.Combine(_paths.DatabaseCacheDirectory, "database.json.meta")));
    }

    [Fact]
    public async Task NotModifiedServesCache()
    {
        int requestCount = 0;
        StubHandler handler = new(_ =>
        {
            requestCount++;
            return requestCount == 1
                ? OkResponse(DatabaseJson())
                : new HttpResponseMessage(HttpStatusCode.NotModified);
        });
        using HttpClient http = new(handler);
        ModIndexClient client = new(http, _paths);

        ModIndexLoadResult first = await client.LoadAsync("https://example.invalid/database.json");
        Assert.Equal(ModIndexSource.Network, first.Source);

        ModIndexLoadResult second = await client.LoadAsync("https://example.invalid/database.json");

        Assert.True(second.Success, second.Error);
        Assert.Equal(ModIndexSource.Cache, second.Source);
        Assert.Equal(first.Database!.GeneratedAt, second.Database!.GeneratedAt);
        Assert.Null(second.Error);
        Assert.Null(second.Warning);
        Assert.Contains("etag-1", handler.IfNoneMatchValues[1]!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OfflineFallsBackToCache()
    {
        int requestCount = 0;
        StubHandler handler = new(_ =>
        {
            requestCount++;
            if (requestCount == 1)
            {
                return OkResponse(DatabaseJson());
            }

            throw new HttpRequestException("offline");
        });
        using HttpClient http = new(handler);
        ModIndexClient client = new(http, _paths);

        Assert.True((await client.LoadAsync("https://example.invalid/database.json")).Success);

        ModIndexLoadResult result = await client.LoadAsync("https://example.invalid/database.json");

        Assert.True(result.Success, result.Error);
        Assert.Equal(ModIndexSource.Cache, result.Source);
        Assert.NotNull(result.Database);
        Assert.Null(result.Error);
        Assert.Contains("could not be reached", result.Warning!);
    }

    [Fact]
    public async Task NotModifiedWithoutCacheResendsWithoutConditionalHeaders()
    {
        int requestCount = 0;
        StubHandler handler = new(_ =>
        {
            requestCount++;
            return requestCount == 1
                ? new HttpResponseMessage(HttpStatusCode.NotModified)
                : OkResponse(DatabaseJson());
        });
        using HttpClient http = new(handler);
        ModIndexClient client = new(http, _paths);

        ModIndexLoadResult result = await client.LoadAsync("https://example.invalid/database.json");

        Assert.True(result.Success, result.Error);
        Assert.Equal(ModIndexSource.Network, result.Source);
        Assert.Equal(2, requestCount);
        Assert.Null(handler.IfNoneMatchValues[0]);
        Assert.Null(handler.IfNoneMatchValues[1]);
    }

    [Fact]
    public async Task SchemaUnsupportedFallsBackToCacheWithWarning()
    {
        int requestCount = 0;
        StubHandler handler = new(_ =>
        {
            requestCount++;
            return OkResponse(requestCount == 1 ? DatabaseJson() : DatabaseJson(schemaVersion: 2));
        });
        using HttpClient http = new(handler);
        ModIndexClient client = new(http, _paths);

        Assert.True((await client.LoadAsync("https://example.invalid/database.json")).Success);

        ModIndexLoadResult result = await client.LoadAsync("https://example.invalid/database.json");

        Assert.True(result.Success, result.Error);
        Assert.True(result.SchemaUnsupported);
        Assert.Equal(ModIndexSource.Cache, result.Source);
        Assert.Null(result.Error);
        Assert.Contains("Unsupported database schema version 2", result.Warning!);
    }

    [Fact]
    public async Task ParseFailureFallsBackToCacheWithWarning()
    {
        int requestCount = 0;
        StubHandler handler = new(_ =>
        {
            requestCount++;
            return requestCount == 1
                ? OkResponse(DatabaseJson())
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{ not json", Encoding.UTF8, "application/json"),
                };
        });
        using HttpClient http = new(handler);
        ModIndexClient client = new(http, _paths);

        Assert.True((await client.LoadAsync("https://example.invalid/database.json")).Success);

        ModIndexLoadResult result = await client.LoadAsync("https://example.invalid/database.json");

        Assert.True(result.Success, result.Error);
        Assert.Equal(ModIndexSource.Cache, result.Source);
        Assert.Null(result.Error);
        Assert.Contains("could not be parsed", result.Warning!);
    }

    [Fact]
    public async Task CurrentStaysNullWhenLoadFailsWithoutCache()
    {
        StubHandler handler = new(_ => throw new HttpRequestException("offline"));
        using HttpClient http = new(handler);
        ModIndexClient client = new(http, _paths);

        ModIndexLoadResult result = await client.LoadAsync("https://example.invalid/database.json");

        Assert.False(result.Success);
        Assert.NotNull(result.Error);
        Assert.Null(result.Warning);
        Assert.Null(client.Current);
        Assert.Null(client.CachedDatabase);
        Assert.Null(client.Source);
    }

    [Fact]
    public async Task UnsupportedSchemaIsRefused()
    {
        StubHandler handler = new(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(DatabaseJson(schemaVersion: 2), Encoding.UTF8, "application/json"),
        });
        using HttpClient http = new(handler);
        ModIndexClient client = new(http, _paths);

        ModIndexLoadResult result = await client.LoadAsync("https://example.invalid/database.json");

        Assert.False(result.Success);
        Assert.True(result.SchemaUnsupported);
        Assert.Contains("Unsupported database schema version 2", result.Error!);
    }

    [Fact]
    public async Task LocalFilePathIsReadDirectly()
    {
        string jsonPath = System.IO.Path.Combine(_temp.Path, "database.json");
        File.WriteAllText(jsonPath, DatabaseJson());

        using HttpClient http = new(new StubHandler(_ => throw new InvalidOperationException("no network")));
        ModIndexClient client = new(http, _paths);

        ModIndexLoadResult result = await client.LoadAsync(jsonPath);

        Assert.True(result.Success, result.Error);
        Assert.Equal(ModIndexSource.Network, result.Source);
        Assert.NotNull(result.Database);
        Assert.True(result.IsLocal);
    }

    [Fact]
    public async Task FileUriIsReadDirectly()
    {
        string jsonPath = System.IO.Path.Combine(_temp.Path, "database.json");
        File.WriteAllText(jsonPath, DatabaseJson());
        string fileUri = new Uri(jsonPath).AbsoluteUri;

        using HttpClient http = new(new StubHandler(_ => throw new InvalidOperationException("no network")));
        ModIndexClient client = new(http, _paths);

        ModIndexLoadResult result = await client.LoadAsync(fileUri);

        Assert.True(result.Success, result.Error);
        Assert.NotNull(result.Database);
        Assert.True(result.IsLocal);
    }

    private static HttpResponseMessage OkResponse(string json)
    {
        HttpResponseMessage response = new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        response.Headers.TryAddWithoutValidation("ETag", "W/\"etag-1\"");
        response.Content.Headers.LastModified = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        return response;
    }

    private static string DatabaseJson(int schemaVersion = 1) =>
        ModDbJson.SerializeModDatabase(new ModDatabase
        {
            SchemaVersion = schemaVersion,
            GeneratedAt = new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero),
            Mods =
            [
                new DatabaseMod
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
                },
            ],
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
