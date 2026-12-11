using System.Reflection;
using Manager.App.Controls;
using Manager.App.Services;
using Manager.App.ViewModels;
using Manager.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Manager.App.Boot;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddConstanceManagerServices(this IServiceCollection services, AppBootOptions options)
    {
        services.AddSingleton(new AppPaths(options.DataDirectory));
        services.AddSingleton<IAppPaths>(sp => sp.GetRequiredService<AppPaths>());
        services.AddSingleton<ISettingsStore, SettingsStore>();
        services.AddSingleton<IUiSettingsStore, UiSettingsStore>();
        services.AddSingleton<IRegistryReader, WindowsRegistryReader>();
        services.AddSingleton<IGameLocator>(sp => new GameLocator(
            sp.GetRequiredService<IRegistryReader>(),
            GameLocator.DefaultCommonLocations()));
        services.AddSingleton<IGameVersionProvider, GameVersionProvider>();

        services.AddSingleton<ILoggerFactory>(sp => new FileLoggerFactory(
            Path.Combine(sp.GetRequiredService<IAppPaths>().DataDirectory, "logs")));
        services.AddSingleton(typeof(ILogger<>), typeof(FileLogger<>));

        services.AddSingleton(_ => CreateHttpClient());
        services.AddSingleton<IModIndexClient, ModIndexClient>();
        services.AddSingleton<IModMetaClient, ModMetaClient>();
        services.AddSingleton<IBepInExInstaller>(sp => new BepInExInstaller(
            sp.GetRequiredService<HttpClient>(),
            sp.GetRequiredService<IAppPaths>(),
            sp.GetService<ILogger<BepInExInstaller>>(),
            null,
            IsLocalDatabase(sp.GetRequiredService<ISettingsStore>().Load().DatabaseUrl)));
        services.AddSingleton<IInstalledModScanner, InstalledModScanner>();
        services.AddSingleton<IDependencyResolver, DependencyResolver>();
        services.AddSingleton<IInstallService>(sp => new InstallService(
            sp.GetRequiredService<IInstalledModScanner>(),
            sp.GetRequiredService<IAppPaths>(),
            sp.GetRequiredService<HttpClient>(),
            sp.GetService<ILogger<InstallService>>(),
            null,
            sp.GetRequiredService<IDependencyResolver>(),
            IsLocalDatabase(sp.GetRequiredService<ISettingsStore>().Load().DatabaseUrl)));
        services.AddSingleton<IGameLauncher, GameLauncher>();

        services.AddSingleton<IconCache>();
        services.AddSingleton<IReadmeService, ReadmeService>();
        services.AddSingleton<NotificationService>();
        services.AddSingleton<IDialogService, DialogService>();

        services.AddSingleton<BrowseViewModel>();
        services.AddSingleton<InstalledViewModel>();
        services.AddSingleton<GameSelectionViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<ShellViewModel>();

        options.ConfigureServices?.Invoke(services);
        return services;
    }

    private static HttpClient CreateHttpClient()
    {
        string? version = typeof(ServiceCollectionExtensions).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrEmpty(version))
        {
            version = typeof(ServiceCollectionExtensions).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        }

        int separator = version.IndexOf('+', StringComparison.Ordinal);
        if (separator > 0)
        {
            version = version[..separator];
        }

        var client = new HttpClient(new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AutomaticDecompression = System.Net.DecompressionMethods.All,
        })
        {
            Timeout = TimeSpan.FromMinutes(10),
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"ConstanceModManager/{version}");
        return client;
    }

    private static bool IsLocalDatabase(string url) =>
        !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || uri.IsFile;
}