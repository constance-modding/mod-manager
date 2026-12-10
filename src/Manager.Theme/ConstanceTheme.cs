using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Manager.Core.GameData;

namespace Manager.Theme;

public static class ConstanceTheme
{
    private const string FontCollectionKey = "fonts:Constance";

    private static readonly HashSet<string> LastFontPaths = new(StringComparer.Ordinal);

    public static async Task<ThemeLoadResult> ApplyAsync(
        Application app,
        string? gameDir,
        string cacheDir,
        CancellationToken ct = default)
    {
        EnsureFallbackStyles(app);
        ConstanceFluentOverrides.Install(app);

        ThemeMap map = LoadMap(cacheDir);
        PublishFallbackDefaults(app, map);

        if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
        {
            return new ThemeLoadResult(false, true, "Game directory not provided or missing; fallback theme applied.", null);
        }

        try
        {
            var cache = new ThemeAssetCache(cacheDir, gameDir, map);

            ThemeExtractionResult extracted = await Task.Run(async () =>
            {
                ThemeExtractionResult? cached = cache.TryLoadCached();
                if (cached != null)
                {
                    return cached;
                }

                using UnityGameData gameData = UnityGameData.Open(gameDir, cacheDir, BuildIncludeFilter(map), ct);
                return await cache.ExtractAsync(gameData, ct).ConfigureAwait(false);
            }, ct).ConfigureAwait(false);

            string? version = extracted.GameVersion ?? extracted.UnityVersion;
            return await PublishAsync(app, map, extracted, version).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new ThemeLoadResult(false, true, ex.Message, null);
        }
    }

    private static async Task<ThemeLoadResult> PublishAsync(
        Application app,
        ThemeMap map,
        ThemeExtractionResult extracted,
        string? version)
    {
        var missingRoles = new List<string>();
        int loadedImages = 0;
        int loadedFonts = 0;

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            foreach ((string role, ThemeImageAsset asset) in extracted.Images)
            {
                try
                {
                    using var stream = File.OpenRead(asset.PngPath);
                    SetResource(app, ThemeKeys.ImageKeyForRole(role), new Bitmap(stream));
                    SetResource(app, ThemeKeys.BorderKeyForRole(role), asset.Border.ToThickness());
                    loadedImages++;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    missingRoles.Add(role);
                }
            }

            (int fonts, _, _) = PublishFonts(app, extracted.Fonts);
            loadedFonts = fonts;
        });

        foreach (string role in map.Roles.Keys)
        {
            if (!extracted.Images.ContainsKey(role) && !extracted.Fonts.ContainsKey(role))
            {
                missingRoles.Add(role);
            }
        }

        if (loadedImages + loadedFonts == 0)
        {
            return new ThemeLoadResult(false, true, "No mapped game asset found", version, loadedImages, loadedFonts, missingRoles);
        }

        // The game window shows the WindowBackground sprite, so panes get a
        // translucent panel to let the brush strokes show through.
        await Dispatcher.UIThread.InvokeAsync(() => SetResource(app, ThemeKeys.PaneColor, Brush("#E02B1C2D")));

        return new ThemeLoadResult(true, false, null, version, loadedImages, loadedFonts, missingRoles);
    }

    private static (int Loaded, string? Title, string? Body) PublishFonts(
        Application app,
        IReadOnlyDictionary<string, string> fonts)
    {
        string? titlePath = fonts.TryGetValue("TitleFont", out string? t) && File.Exists(t) ? t : null;
        string? bodyPath = fonts.TryGetValue("BodyFont", out string? b) && File.Exists(b) ? b : null;
        if (titlePath == null && bodyPath == null)
        {
            return (0, null, null);
        }

        var collection = new ConstanceFontCollection();
        string? titleFamily = titlePath != null ? collection.AddFontFile(titlePath) : null;
        string? bodyFamily = bodyPath != null ? collection.AddFontFile(bodyPath) : null;
        if (titleFamily == null && bodyFamily == null)
        {
            return (0, null, null);
        }

        if (!FontPathsUnchanged(titlePath, bodyPath))
        {
            FontManager.Current.AddFontCollection(collection);
            LastFontPaths.Clear();
            if (titlePath != null)
            {
                LastFontPaths.Add(titlePath);
            }

            if (bodyPath != null)
            {
                LastFontPaths.Add(bodyPath);
            }
        }

        int loaded = 0;
        if (titleFamily != null)
        {
            SetResource(app, ThemeKeys.TitleFont, new FontFamily($"{FontCollectionKey}#{titleFamily}"));
            loaded++;
        }

        if (bodyFamily != null)
        {
            SetResource(app, ThemeKeys.BodyFont, new FontFamily($"{FontCollectionKey}#{bodyFamily}"));
            loaded++;
        }

        SetResource(app, ThemeKeys.TitleFontWeight, FontWeight.Bold);
        return (loaded, titleFamily, bodyFamily);
    }

    private static bool FontPathsUnchanged(string? titlePath, string? bodyPath)
    {
        if (LastFontPaths.Count == 0)
        {
            return false;
        }

        return (titlePath == null || LastFontPaths.Contains(titlePath))
            && (bodyPath == null || LastFontPaths.Contains(bodyPath));
    }

    private static ThemeMap LoadMap(string cacheDir)
    {
        string[] candidates =
        {
            Path.Combine(cacheDir, "theme-map.json"),
            Path.Combine(AppContext.BaseDirectory, "theme-map.json"),
        };

        foreach (string path in candidates)
        {
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                return ThemeMap.LoadFromFile(path);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
            }
        }

        return ThemeMap.LoadFromEmbeddedResource();
    }

    private static Func<string, bool> BuildIncludeFilter(ThemeMap map)
    {
        var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (ThemeRoleEntry entry in map.Roles.Values)
        {
            if (!string.IsNullOrEmpty(entry.Source))
            {
                sources.Add(entry.Source);
            }
        }

        return fileName =>
            fileName.Equals("data.unity3d", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("textures-ui", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("textures-common", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("fonts-", StringComparison.OrdinalIgnoreCase)
            || sources.Contains(fileName);
    }

    private static void EnsureFallbackStyles(Application app)
    {
        bool already = false;
        foreach (IStyle style in app.Styles)
        {
            if (style is FallbackTheme)
            {
                already = true;
                break;
            }
        }

        if (!already)
        {
            app.Styles.Add(new FallbackTheme());
        }
    }

    private static void PublishFallbackDefaults(Application app, ThemeMap map)
    {
        SetResource(app, ThemeKeys.AccentColor, Brush("#F9E9D3"));
        SetResource(app, ThemeKeys.BackgroundColor, Brush("#100A13"));
        SetResource(app, ThemeKeys.PanelColor, Brush("#2B1C2D"));
        SetResource(app, ThemeKeys.PaneColor, Brush("#2B1C2D"));
        SetResource(app, ThemeKeys.BorderColor, Brush("#605062"));
        SetResource(app, ThemeKeys.TextColor, Brush("#F3E9D3"));
        SetResource(app, ThemeKeys.OnAccentColor, Brush("#1A1020"));

        foreach (string role in map.Roles.Keys)
        {
            SetResource(app, ThemeKeys.BorderKeyForRole(role), new Thickness(0));
        }

        SetResource(app, ThemeKeys.TitleFont, FontFamily.Default);
        SetResource(app, ThemeKeys.BodyFont, FontFamily.Default);
        SetResource(app, ThemeKeys.TitleFontWeight, FontWeight.Bold);
    }

    private static SolidColorBrush Brush(string color) => new(Color.Parse(color));

    private static void SetResource(Application app, string key, object value)
    {
        if (app.Resources.TryGetResource(key, ThemeVariant.Default, out object? existing)
            && existing is IDisposable disposable
            && !ReferenceEquals(disposable, value))
        {
            try
            {
                disposable.Dispose();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
            }
        }

        app.Resources[key] = value;
    }

    private sealed class ConstanceFontCollection : FontCollectionBase
    {
        public override Uri Key { get; } = new(FontCollectionKey, UriKind.Absolute);

        public string? AddFontFile(string path)
        {
            try
            {
                using FileStream stream = File.OpenRead(path);
                if (TryAddGlyphTypeface(stream, out GlyphTypeface? glyphTypeface) && glyphTypeface != null)
                {
                    return glyphTypeface.FamilyName;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
            }

            return null;
        }
    }
}
