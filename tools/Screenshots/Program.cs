using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Manager.App;
using Manager.App.Boot;
using Manager.App.ViewModels;
using Manager.App.Views;
using Manager.Core;
using Microsoft.Extensions.DependencyInjection;
using ModDb.Models;

namespace Screenshots;

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            Run(args);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            Console.Error.WriteLine(Usage);
            return 1;
        }
    }

    private const string Usage =
        "Usage: Screenshots --out <directory> [--theme fallback|game] [--profile setup|configured|live] " +
        "[--game <path>] [--database-url <url>] [--meta-url <url>]";

    private static void Run(string[] args)
    {
        string? outDirectory = GetArg(args, "--out", null);
        if (string.IsNullOrWhiteSpace(outDirectory))
        {
            throw new ArgumentException("--out is required.");
        }

        string theme = GetArg(args, "--theme", "fallback")!;
        string profile = GetArg(args, "--profile", "configured")!;
        string? gameDirectory = GetArg(args, "--game", null);

        if (theme is not ("fallback" or "game"))
        {
            throw new ArgumentException($"Unknown theme: {theme}");
        }

        if (profile is not ("setup" or "configured" or "live"))
        {
            throw new ArgumentException($"Unknown profile: {profile}");
        }

        Directory.CreateDirectory(outDirectory);

        string workDirectory = Path.Combine(Path.GetTempPath(), $"T6-shots-{theme}-{profile}");
        if (Directory.Exists(workDirectory))
        {
            Directory.Delete(workDirectory, recursive: true);
        }

        string dataDirectory = Path.Combine(workDirectory, "data");
        Directory.CreateDirectory(dataDirectory);

        GameStore gameStore = GameStore.Manual;
        IReadOnlyList<GameInstall>? setupInstalls = null;
        string? databaseUrlArg = GetArg(args, "--database-url", null);
        string databaseUrl;
        bool needsSampleDatabase;
        string? metaUrlArg = GetArg(args, "--meta-url", null);

        if (profile == "live")
        {
            if (string.IsNullOrWhiteSpace(gameDirectory) || !Directory.Exists(gameDirectory))
            {
                throw new ArgumentException("--game <path> is required for the live profile.");
            }

            gameStore = GameStore.Steam;
            databaseUrl = databaseUrlArg ?? ModIndexClient.DefaultDatabaseUrl;
            needsSampleDatabase = false;
        }
        else if (profile == "configured")
        {
            if (!string.IsNullOrWhiteSpace(gameDirectory))
            {
                gameStore = GameStore.Steam;
            }
            else
            {
                gameDirectory = SampleData.CreateFakeGame(Path.Combine(workDirectory, "game"));
            }

            databaseUrl = databaseUrlArg ?? SampleDatabaseUrl(workDirectory);
            needsSampleDatabase = databaseUrlArg == null;
        }
        else
        {
            gameDirectory = null;
            databaseUrl = databaseUrlArg ?? SampleDatabaseUrl(workDirectory);
            needsSampleDatabase = databaseUrlArg == null;
            setupInstalls =
            [
                FakeGameLocator.Create(SampleData.CreateFakeGame(Path.Combine(workDirectory, "Steam", "Constance")), GameStore.Steam),
                FakeGameLocator.Create(SampleData.CreateFakeGame(Path.Combine(workDirectory, "GOG Games", "Constance")), GameStore.Gog),
            ];
        }

        string? metaUrl = metaUrlArg ?? (profile == "live" ? ModMetaClient.DefaultMetaUrl : SampleMetaUrl(workDirectory));

        File.WriteAllText(Path.Combine(dataDirectory, "ui-settings.json"),
            $$"""{ "themeMode": "{{(theme == "game" ? "Game" : "Fallback")}}" }""");

        var services = new ServiceCollection();
        services.AddConstanceManagerServices(new AppBootOptions
        {
            DataDirectory = dataDirectory,
            ConfigureServices = c =>
            {
                c.AddSingleton<IGameLocator>(setupInstalls != null
                    ? new FakeGameLocator(setupInstalls)
                    : new FakeGameLocator(gameDirectory, gameStore));
                c.AddSingleton<Manager.App.Services.IReadmeService>(new FakeReadmeService());
            },
        });
        IServiceProvider provider = services.BuildServiceProvider();

        ISettingsStore settingsStore = provider.GetRequiredService<ISettingsStore>();
        settingsStore.SaveAsync(new AppSettings
        {
            GamePath = gameDirectory,
            DatabaseUrl = databaseUrl,
            MetaUrl = metaUrl,
        }).GetAwaiter().GetResult();

        AppBuilder builder = AppBuilder.Configure(() => new App(provider))
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .UseSkia()
            .WithInterFont();
        App app = (App)builder.SetupWithoutStarting().Instance!;

        // Sample icons use WriteableBitmap, which needs the Skia render interface registered by SetupWithoutStarting.
        if (needsSampleDatabase)
        {
            SampleData.CreateSampleDatabase(workDirectory);
        }

        if (metaUrlArg == null && profile != "live")
        {
            SampleData.CreateSampleMeta(workDirectory);
        }

        WaitUntil(() => app.StartupCompleted.IsCompleted, TimeSpan.FromSeconds(240), "startup");

        Window window = app.MainWindow ?? throw new InvalidOperationException("App.MainWindow is null.");
        window.Show();
        WaitForLayout(window);

        ShellViewModel shell = provider.GetRequiredService<ShellViewModel>();
        string prefix = $"{profile}-{theme}";
        Console.WriteLine($"Run {prefix}: game={(gameDirectory ?? "none")}, database={databaseUrl}");

        if (profile == "setup")
        {
            shell.GameSelection.VersionsTask.GetAwaiter().GetResult();
            Console.WriteLine($"  detected installs: {shell.GameSelection.Installs.Count}");
            Capture(window, Path.Combine(outDirectory, $"{prefix}-setup.png"));
            Console.WriteLine($"Done: {outDirectory}");
            return;
        }

        if (profile == "live")
        {
            WaitUntil(() => shell.Browse.Mods.Count > 0 || shell.Browse.HasLoadError,
                TimeSpan.FromSeconds(90), "live database");
            Console.WriteLine($"  browse: mods={shell.Browse.Mods.Count}, error={shell.Browse.LoadError ?? "none"}");
            Capture(window, Path.Combine(outDirectory, $"{prefix}-browse.png"));
            Console.WriteLine($"Done: {outDirectory}");
            return;
        }

        Capture(window, Path.Combine(outDirectory, $"{prefix}-browse.png"));

        WaitUntil(() => shell.Browse.Meta != null, TimeSpan.FromSeconds(30), "meta index");
        Pump(300);
        Capture(window, Path.Combine(outDirectory, $"{prefix}-browse-rated.png"));

        SelectModForDetail(shell);
        WaitUntil(() => shell.Browse.Detail is { IsReadmeLoading: false }, TimeSpan.FromSeconds(30), "mod detail");
        WaitUntil(() => shell.Browse.Detail is { Banner: not null } d && d.Screenshots.All(s => s.Thumbnail != null || d.Screenshots.Count == 0), TimeSpan.FromSeconds(15), "meta images");
        Pump(300);
        Capture(window, Path.Combine(outDirectory, $"{prefix}-browse-detail.png"));

        if (shell.Browse.Detail is { Screenshots.Count: > 0 } withShots)
        {
            var viewer = new ImageViewerViewModel(withShots.Name, withShots.Screenshots[0].Image.Caption)
            {
                Image = withShots.Screenshots[0].Thumbnail,
                IsLoading = false,
            };
            var viewerDialog = new ImageViewerDialog { DataContext = viewer };
            viewerDialog.Show();
            PumpDialog(viewerDialog);
            Capture(viewerDialog, Path.Combine(outDirectory, $"{prefix}-image-viewer.png"));
            viewerDialog.Close();
        }

        CaptureInstallPlan(provider, shell, gameDirectory!, Path.Combine(outDirectory, $"{prefix}-install-plan.png"));

        shell.CurrentSection = ShellSection.Installed;
        Pump(500);
        WaitUntil(() => !shell.Installed.IsLoading, TimeSpan.FromSeconds(60), "installed list");
        Capture(window, Path.Combine(outDirectory, $"{prefix}-installed.png"));
        CaptureScaled(window, Path.Combine(outDirectory, $"{prefix}-installed-closeup.png"), 2);

        shell.Installed.Mods[^1].Icon = null;
        CaptureScaled(window, Path.Combine(outDirectory, $"{prefix}-installed-placeholder.png"), 2);

        shell.Installed.SearchText = "diff";
        Pump(300);
        Capture(window, Path.Combine(outDirectory, $"{prefix}-installed-search.png"));
        shell.Installed.SearchText = string.Empty;
        shell.Installed.SelectedSort = shell.Installed.SortOptions[3];
        Pump(300);
        Capture(window, Path.Combine(outDirectory, $"{prefix}-installed-sorted.png"));
        shell.Installed.SelectedSort = shell.Installed.SortOptions[0];

        ModDatabase? database = shell.Installed.Database;
        shell.Installed.Database = null;
        shell.Installed.RefreshCommand.Execute(null);
        Pump(500);
        WaitUntil(() => !shell.Installed.IsLoading, TimeSpan.FromSeconds(60), "installed list refresh");
        Console.WriteLine($"  update all enabled without updates: {shell.Installed.CanUpdateAll}");
        Capture(window, Path.Combine(outDirectory, $"{prefix}-installed-no-updates.png"));
        shell.Installed.Database = database;

        shell.CurrentSection = ShellSection.Settings;
        Pump(400);
        Capture(window, Path.Combine(outDirectory, $"{prefix}-settings.png"));

        double originalHeight = window.Height;
        window.Height = 1500;
        WaitForLayout(window);
        Pump(500);
        window.UpdateLayout();
        Capture(window, Path.Combine(outDirectory, $"{prefix}-settings-full.png"));
        window.Height = originalHeight;

        Console.WriteLine($"Done: {outDirectory}");
    }

    private static void SelectModForDetail(ShellViewModel shell)
    {
        ModListItemViewModel? item =
            shell.Browse.Mods.FirstOrDefault(m => m.Id == "net.itsthesky.ConstanceDifficultyTweaker") ??
            shell.Browse.Mods.FirstOrDefault();
        if (item != null)
        {
            shell.Browse.SelectedMod = item;
        }
    }

    private static void CaptureInstallPlan(IServiceProvider provider, ShellViewModel shell, string gameDirectory, string path)
    {
        ModDatabase database = shell.Browse.Database ?? throw new InvalidOperationException("No database loaded.");
        IDependencyResolver resolver = provider.GetRequiredService<IDependencyResolver>();
        IInstalledModScanner scanner = provider.GetRequiredService<IInstalledModScanner>();
        IReadOnlyList<InstalledMod> installed = scanner.ScanAsync(gameDirectory).GetAwaiter().GetResult();

        ResolutionPlan plan = resolver.Resolve(new ResolutionRequest
        {
            Requests = [new ModRequest("constance-modding.FasterLoading")],
            Database = database,
            InstalledMods = installed,
            GameVersion = shell.GameVersion,
        });

        var viewModel = new InstallPlanDialogViewModel(
            plan, database, gameDirectory, "Faster Loading", provider.GetRequiredService<IInstallService>());
        Console.WriteLine($"  plan: success={plan.Success}, operations={plan.Operations.Count}, warnings={plan.Warnings.Count}, error={plan.Error ?? "none"}");
        var dialog = new InstallPlanDialog { DataContext = viewModel };
        dialog.Show();
        PumpDialog(dialog);
        Capture(dialog, path);

        viewModel.ConfirmCommand.ExecuteAsync(null);
        WaitUntil(() => viewModel.IsFinished, TimeSpan.FromSeconds(60), "install");
        Console.WriteLine($"  install result: {viewModel.ResultText}");
        PumpDialog(dialog);
        Capture(dialog, path.Replace("-install-plan.png", "-install-plan-failed.png"));
        dialog.Close();

        var successViewModel = new InstallPlanDialogViewModel(
            plan, database, gameDirectory, "Faster Loading", AlwaysSucceedsInstallService.Create());
        var successDialog = new InstallPlanDialog { DataContext = successViewModel };
        successDialog.Show();
        PumpDialog(successDialog);
        successViewModel.ConfirmCommand.ExecuteAsync(null);
        WaitUntil(() => successViewModel.IsFinished, TimeSpan.FromSeconds(30), "simulated install");
        PumpDialog(successDialog);
        Capture(successDialog, path.Replace("-install-plan.png", "-install-plan-done.png"));
        successDialog.Close();
    }

    private static void PumpDialog(Window dialog)
    {
        Pump(300);
        double previousHeight = -1;
        for (int i = 0; i < 15 && Math.Abs(dialog.Bounds.Height - previousHeight) > 0.5; i++)
        {
            previousHeight = dialog.Bounds.Height;
            dialog.UpdateLayout();
            Pump(120);
        }
    }

    private static void WaitForLayout(Window window)
    {
        WaitUntil(() => window.Bounds.Width > 1 && window.Bounds.Height > 1, TimeSpan.FromSeconds(20), "window layout");
        if (window.Bounds.Width <= 1 || window.Bounds.Height <= 1)
        {
            window.Measure(new Size(1280, 800));
            window.Arrange(new Rect(0, 0, 1280, 800));
            window.UpdateLayout();
            Pump(300);
        }
    }

    private static void Capture(Window window, string path)
    {
        Pump(400);
        int width = Math.Max(1, (int)Math.Ceiling(window.Bounds.Width));
        int height = Math.Max(1, (int)Math.Ceiling(window.Bounds.Height));
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height));
        bitmap.Render(window);
        bitmap.Save(path, PngBitmapEncoderOptions.Default);
        Console.WriteLine($"  captured {Path.GetFileName(path)} ({width}x{height})");
    }

    private static void CaptureScaled(Window window, string path, int scale)
    {
        Pump(400);
        int width = Math.Max(1, (int)Math.Ceiling(window.Bounds.Width)) * scale;
        int height = Math.Max(1, (int)Math.Ceiling(window.Bounds.Height)) * scale;
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96 * scale, 96 * scale));
        bitmap.Render(window);
        bitmap.Save(path, PngBitmapEncoderOptions.Default);
        Console.WriteLine($"  captured {Path.GetFileName(path)} ({width}x{height})");
    }

    private static void Pump(int milliseconds)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.ElapsedMilliseconds < milliseconds)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
    }

    private static void WaitUntil(Func<bool> condition, TimeSpan timeout, string what)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!condition() && stopwatch.Elapsed < timeout)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(15);
        }

        if (!condition())
        {
            Console.Error.WriteLine($"Warning: timed out waiting for {what}.");
        }
    }

    private static string SampleMetaUrl(string workDirectory) =>
        "file:///" + Path.Combine(workDirectory, "meta.json").Replace('\\', '/');

    private static string SampleDatabaseUrl(string workDirectory) =>
        "file:///" + Path.Combine(workDirectory, "database.json").Replace('\\', '/');

    private static string? GetArg(string[] args, string name, string? defaultValue)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return defaultValue;
    }
}