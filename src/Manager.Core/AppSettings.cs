namespace Manager.Core;

public sealed record AppSettings
{
    public string? GamePath { get; init; }

    public string DatabaseUrl { get; init; } = ModIndexClient.DefaultDatabaseUrl;

    public DateTimeOffset? LastIndexCheckUtc { get; init; }
}