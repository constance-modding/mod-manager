using System.Text.Json;
using System.Text.Json.Serialization;
using Manager.Core;
using Microsoft.Extensions.Logging;

namespace Manager.App.Boot;

public sealed record UiSettings
{
    public ThemeMode ThemeMode { get; init; } = ThemeMode.Game;
}

public interface IUiSettingsStore
{
    UiSettings Load();

    Task SaveAsync(UiSettings settings, CancellationToken cancellationToken = default);
}

public sealed class UiSettingsStore : IUiSettingsStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly IAppPaths _paths;
    private readonly ILogger<UiSettingsStore>? _logger;

    public UiSettingsStore(IAppPaths paths, ILogger<UiSettingsStore>? logger = null)
    {
        _paths = paths;
        _logger = logger;
    }

    public UiSettings Load()
    {
        try
        {
            string path = ResolveFilePath();
            if (File.Exists(path))
            {
                UiSettings? loaded = JsonSerializer.Deserialize<UiSettings>(File.ReadAllText(path), SerializerOptions);
                if (loaded != null)
                {
                    return loaded;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger?.LogWarning(ex, "ui-settings.json could not be read; using defaults.");
        }

        return new UiSettings();
    }

    public async Task SaveAsync(UiSettings settings, CancellationToken cancellationToken = default)
    {
        _paths.EnsureDirectories();
        string path = ResolveFilePath();
        string tempPath = path + ".tmp";
        string json = JsonSerializer.Serialize(settings, SerializerOptions);
        await File.WriteAllTextAsync(tempPath, json, cancellationToken);
        File.Move(tempPath, path, overwrite: true);
    }

    private string ResolveFilePath()
    {
        string? directory = Path.GetDirectoryName(_paths.SettingsFilePath);
        return Path.Combine(directory ?? _paths.DataDirectory, "ui-settings.json");
    }
}