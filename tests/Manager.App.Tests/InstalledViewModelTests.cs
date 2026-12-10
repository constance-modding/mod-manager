using Manager.App.Services;
using Manager.App.ViewModels;
using Manager.Core;

namespace Manager.App.Tests;

public class InstalledViewModelTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "T10-" + Guid.NewGuid().ToString("N"));

    public InstalledViewModelTests() => Directory.CreateDirectory(_directory);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static InstalledModItemViewModel Item(string id, string? name, bool enabled, DateTime? at = null, string? update = null)
    {
        var item = new InstalledModItemViewModel(new InstalledMod
        {
            Id = id,
            Name = name,
            InstallPath = id,
            IsEnabled = enabled,
        })
        {
            InstalledAt = at ?? DateTime.MinValue,
        };
        if (update != null)
        {
            item.SetUpdate(update);
        }

        return item;
    }

    [Fact]
    public void Arrange_FiltersByNameOrIdIgnoringCase()
    {
        InstalledModItemViewModel[] items =
        [
            Item("a.faster", "Faster Loading", true),
            Item("b.other", "Other", true),
            Item("c.x", "Zed", true),
        ];

        Assert.Equal(["a.faster"], InstalledViewModel.Arrange(items, " LOADING ", InstalledSort.NameAscending).Select(i => i.Id));
        Assert.Equal(["b.other"], InstalledViewModel.Arrange(items, "B.OTH", InstalledSort.NameAscending).Select(i => i.Id));
        Assert.Equal(3, InstalledViewModel.Arrange(items, "", InstalledSort.NameAscending).Count);
    }

    [Fact]
    public void Arrange_SortsByEachOption()
    {
        InstalledModItemViewModel[] items =
        [
            Item("a", "Alpha", false, new DateTime(2026, 1, 1)),
            Item("b", "Bravo", true, new DateTime(2026, 3, 1), update: "2.0.0"),
            Item("c", "Charlie", true, new DateTime(2026, 2, 1)),
        ];

        Assert.Equal(["a", "b", "c"], InstalledViewModel.Arrange(items, null, InstalledSort.NameAscending).Select(i => i.Id));
        Assert.Equal(["c", "b", "a"], InstalledViewModel.Arrange(items, null, InstalledSort.NameDescending).Select(i => i.Id));
        Assert.Equal(["b", "c", "a"], InstalledViewModel.Arrange(items, null, InstalledSort.RecentlyInstalled).Select(i => i.Id));
        Assert.Equal(["b", "c", "a"], InstalledViewModel.Arrange(items, null, InstalledSort.EnabledFirst).Select(i => i.Id));
        Assert.Equal("b", InstalledViewModel.Arrange(items, null, InstalledSort.UpdatesFirst)[0].Id);
    }

    private async Task<(InstalledViewModel Vm, FakeInstallService Service, NotificationService Notifications)> CreateAsync(
        Func<string, bool>? isRunning = null)
    {
        var service = new FakeInstallService();
        var notifications = new NotificationService();
        var vm = new InstalledViewModel(
            new FakeScanner(
                new InstalledMod { Id = "constance-modding.constancekit", InstallPath = "k", Name = "ConstanceKit", IsEnabled = true },
                new InstalledMod { Id = "x.on", InstallPath = "x", Name = "On", IsEnabled = true },
                new InstalledMod { Id = "x.off", InstallPath = "y", Name = "Off", IsEnabled = false }),
            service,
            new FakeDialogs(),
            notifications,
            new IconCache(new AppPaths(_directory), new HttpClient()))
        {
            GameDirectory = _directory,
            IsGameRunning = isRunning ?? (_ => false),
        };
        await vm.LoadAsync();
        return (vm, service, notifications);
    }

    [Fact]
    public async Task DisableAll_SkipsConstanceKitAndSendsOneNotification()
    {
        (InstalledViewModel vm, FakeInstallService service, NotificationService notifications) = await CreateAsync();

        await vm.DisableAllCommand.ExecuteAsync(null);

        Assert.Equal([("x.on", false)], service.EnabledCalls);
        Assert.Single(notifications.Items);
    }

    [Fact]
    public async Task EnableAll_EnablesOnlyDisabledMods()
    {
        (InstalledViewModel vm, FakeInstallService service, _) = await CreateAsync();

        await vm.EnableAllCommand.ExecuteAsync(null);

        Assert.Equal([("x.off", true)], service.EnabledCalls);
        Assert.All(vm.Mods, m => Assert.True(m.IsEnabled));
    }

    [Fact]
    public async Task BulkActions_AreRefusedWhileGameRuns()
    {
        (InstalledViewModel vm, FakeInstallService service, NotificationService notifications) =
            await CreateAsync(_ => true);

        await vm.DisableAllCommand.ExecuteAsync(null);
        await vm.EnableAllCommand.ExecuteAsync(null);

        Assert.Empty(service.EnabledCalls);
        Assert.Equal(2, notifications.Items.Count);
    }

    [Fact]
    public async Task SearchTextFiltersVisibleMods()
    {
        (InstalledViewModel vm, _, _) = await CreateAsync();

        vm.SearchText = "off";

        Assert.Equal(["x.off"], vm.Mods.Select(m => m.Id));
        vm.SearchText = "zzz";
        Assert.True(vm.HasNoMatches);
    }
}
