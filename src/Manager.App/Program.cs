using Avalonia;
using Manager.App.Boot;
using Microsoft.Extensions.DependencyInjection;

namespace Manager.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        var services = new ServiceCollection();
        services.AddConstanceManagerServices(new AppBootOptions());
        IServiceProvider provider = services.BuildServiceProvider();

        BuildApp(provider).StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildApp(IServiceProvider provider) =>
        AppBuilder.Configure(() => new App(provider))
            .UsePlatformDetect()
            .WithInterFont();
}