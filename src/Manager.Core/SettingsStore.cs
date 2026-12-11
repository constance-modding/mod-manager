using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Manager.Core;

public interface ISettingsStore
{
    AppSettings Load();

    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default);
}

public sealed class SettingsStore : ISettingsStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private readonly IAppPaths _paths;
    private readonly ILogger<SettingsStore> _logger;

    public SettingsStore(IAppPaths paths, ILogger<SettingsStore>? logger = null)
    {
        _paths = paths;
        _logger = logger ?? NullLogger<SettingsStore>.Instance;
    }

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(_paths.SettingsFilePath))
            {
                return new AppSettings();
            }

            AppSettings? settings = JsonSerializer.Deserialize<AppSettings>(
                File.ReadAllText(_paths.SettingsFilePath),
                SerializerOptions);
            if (settings is null)
            {
                return new AppSettings();
            }

            if (string.IsNullOrWhiteSpace(settings.DatabaseUrl))
            {
                settings = settings with { DatabaseUrl = ModIndexClient.DefaultDatabaseUrl };
            }

            if (settings.MetaUrl is null)
            {
                settings = settings with { MetaUrl = ModMetaClient.DefaultMetaUrl };
            }

            return settings;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "The settings file could not be read; falling back to defaults.");
            return new AppSettings();
        }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Directory.CreateDirectory(_paths.DataDirectory);
        if (string.Equals(settings.MetaUrl, ModMetaClient.DefaultMetaUrl, StringComparison.Ordinal))
        {
            settings = settings with { MetaUrl = null };
        }

        string json = JsonSerializer.Serialize(settings, SerializerOptions);
        string tempPath = _paths.SettingsFilePath + ".tmp";
        await File.WriteAllTextAsync(tempPath, json, cancellationToken).ConfigureAwait(false);
        File.Move(tempPath, _paths.SettingsFilePath, overwrite: true);
    }
}