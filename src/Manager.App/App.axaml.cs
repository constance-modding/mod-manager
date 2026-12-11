using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Manager.App.Boot;
using Manager.App.Services;
using Manager.App.ViewModels;
using Manager.App.Views;
using Manager.Core;
using Manager.Theme;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Manager.App;

public partial class App : Application
{
    private readonly IServiceProvider _services;
    private readonly TaskCompletionSource _startupCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public App(IServiceProvider services)
    {
        _services = services;
    }

    public Window? MainWindow { get; private set; }

    public Task StartupCompleted => _startupCompleted.Task;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // Both palettes (game and fallback) are dark; keep Fluent control chrome consistent.
        RequestedThemeVariant = ThemeVariant.Dark;

        IAppPaths paths = _services.GetRequiredService<IAppPaths>();
        paths.EnsureDirectories();

        ILoggerFactory loggerFactory = _services.GetRequiredService<ILoggerFactory>();
        NotificationService notifications = _services.GetRequiredService<NotificationService>();
        GlobalExceptionHandlers.Install(
            loggerFactory.CreateLogger("Manager.App"),
            _ => notifications.ShowError("Unexpected error, see the log."));

        // Palette brushes must exist before the first frame; the game theme may load later.
        Styles.Add(new FallbackTheme());

        ShellViewModel shell = _services.GetRequiredService<ShellViewModel>();
        var window = new MainWindow(shell);
        _services.GetRequiredService<IDialogService>().Owner = window;
        MainWindow = window;

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = window;
        }

        _ = RunStartupAsync(shell);
        base.OnFrameworkInitializationCompleted();
    }

    private async Task RunStartupAsync(ShellViewModel shell)
    {
        ILogger logger = _services.GetRequiredService<ILoggerFactory>().CreateLogger("Manager.App.Startup");
        logger.LogInformation("Constance Mod Manager starting.");

        try
        {
            await shell.InitializeAsync();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Startup failed.");
        }

        // Subscribed after startup detection so the first theme apply is the only one.
        shell.GameChanged += () => _ = ReapplyGameThemeAsync(shell, logger);

        Task themeTask = ApplyThemeSafeAsync(shell, logger);

        try
        {
            AppSettings settings = await Task.Run(() => _services.GetRequiredService<ISettingsStore>().Load());
            await shell.LoadDatabaseAsync(settings.DatabaseUrl, settings.MetaUrl);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Database load failed.");
        }

        await themeTask;

        logger.LogInformation("Startup completed.");
        _startupCompleted.TrySetResult();
    }

    private async Task ApplyThemeSafeAsync(ShellViewModel shell, ILogger logger)
    {
        try
        {
            await ApplyThemeAsync(shell, logger);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Theme application failed.");
        }
    }

    private async Task ReapplyGameThemeAsync(ShellViewModel shell, ILogger logger)
    {
        try
        {
            UiSettings uiSettings = await Task.Run(() => _services.GetRequiredService<IUiSettingsStore>().Load());
            if (uiSettings.ThemeMode != ThemeMode.Game)
            {
                return;
            }

            await ApplyThemeAsync(shell, logger);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Theme reapplication failed.");
        }
    }

    private async Task ApplyThemeAsync(ShellViewModel shell, ILogger logger)
    {
        UiSettings uiSettings = _services.GetRequiredService<IUiSettingsStore>().Load();
        IAppPaths paths = _services.GetRequiredService<IAppPaths>();
        string? gameDir = uiSettings.ThemeMode == ThemeMode.Game ? shell.GameDirectory : null;

        ThemeLoadResult result =
            await ConstanceTheme.ApplyAsync(this, gameDir, paths.DataDirectory, CancellationToken.None);

        logger.LogInformation("Theme applied: fallback={Fallback}, images={Images}, fonts={Fonts}, gameVersion={Version}",
            result.UsedFallback, result.LoadedImages, result.LoadedFonts, result.GameVersion ?? "none");

        shell.HasLogo = TryGetResource(ThemeKeys.Logo, ActualThemeVariant, out _);

        if (result.UsedFallback && gameDir != null)
        {
            shell.Notifications.ShowWarning("Game theme unavailable, fallback theme applied: " + result.Reason);
        }
    }
}
