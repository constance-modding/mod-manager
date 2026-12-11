namespace Manager.Core;

public sealed record AppSettings
{
    public string? GamePath { get; init; }

    public string DatabaseUrl { get; init; } = ModIndexClient.DefaultDatabaseUrl;

    public string? MetaUrl { get; init; } = ModMetaClient.DefaultMetaUrl;

    public DateTimeOffset? LastIndexCheckUtc { get; init; }
}