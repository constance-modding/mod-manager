using Manager.App.ViewModels;
using Manager.Core;
using ModDb.Models;

namespace Manager.App.Tests;

public class InstallPlanDialogViewModelTests
{
    private static InstallPlanDialogViewModel Create(FakeInstallService service) =>
        new(new ResolutionPlan(), new ModDatabase(), "game", "Mod", service);

    [Fact]
    public async Task Success_SwitchesToCloseOnlyAndStaysOpen()
    {
        var vm = Create(new FakeInstallService());
        bool closed = false;
        vm.CloseRequested += (_, _) => closed = true;

        await vm.ConfirmCommand.ExecuteAsync(null);

        Assert.True(vm.IsSucceeded);
        Assert.True(vm.IsFinished);
        Assert.False(vm.CanInstall);
        Assert.False(closed);
        Assert.False(vm.Completion.Task.IsCompleted);

        vm.CloseCommand.Execute(null);

        Assert.True(closed);
        Assert.True(await vm.Completion.Task);
    }

    [Fact]
    public async Task Failure_OffersRetryThenSucceeds()
    {
        var service = new FakeInstallService { InstallPlan = _ => new ModOperationResult { Error = "boom" } };
        var vm = Create(service);

        await vm.ConfirmCommand.ExecuteAsync(null);

        Assert.True(vm.IsFailed);
        Assert.Equal("boom", vm.ResultText);

        service.InstallPlan = _ => new ModOperationResult { Success = true };
        await vm.ConfirmCommand.ExecuteAsync(null);

        Assert.True(vm.IsSucceeded);
    }
}
