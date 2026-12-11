using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Manager.App.ViewModels;
using Manager.App.Views;
using Manager.Core;

namespace Manager.App.Services;

public interface IDialogService
{
    Window? Owner { get; set; }

    Task<bool> ConfirmAsync(string title, string message, string confirmText = "OK", string cancelText = "Cancel");

    Task<bool> ShowInstallPlanAsync(InstallPlanDialogViewModel viewModel);

    Task<bool> ShowProgressAsync(string title, Func<IProgress<ModOperationProgress>, CancellationToken, Task<bool>> operation);

    Task ShowImageAsync(ImageViewerViewModel viewModel);

    Task<string?> PickFolderAsync();

    Task SetClipboardAsync(string text);

    void OpenUrl(string url);

    void OpenFolder(string path);
}

public sealed class DialogService : IDialogService
{
    private readonly NotificationService _notifications;

    public DialogService(NotificationService notifications)
    {
        _notifications = notifications;
    }

    public Window? Owner { get; set; }

    public async Task<bool> ConfirmAsync(string title, string message, string confirmText = "OK", string cancelText = "Cancel")
    {
        Window? owner = Owner;
        if (owner == null)
        {
            return false;
        }

        var viewModel = new ConfirmDialogViewModel(title, message, confirmText, cancelText);
        var window = new ConfirmDialog { DataContext = viewModel };
        viewModel.CloseRequested += (_, _) => window.Close();
        window.Closed += (_, _) => viewModel.Completion.TrySetResult(false);

        Task dialogTask = window.ShowDialog(owner);
        bool result = await viewModel.Completion.Task;
        await dialogTask;
        return result;
    }

    public async Task<bool> ShowInstallPlanAsync(InstallPlanDialogViewModel viewModel)
    {
        Window? owner = Owner;
        if (owner == null)
        {
            return false;
        }

        var window = new InstallPlanDialog { DataContext = viewModel };
        viewModel.CloseRequested += (_, _) => window.Close();
        window.Closed += (_, _) => viewModel.Completion.TrySetResult(viewModel.IsSucceeded);

        // The install transaction must not be orphaned by closing the dialog.
        window.Closing += (_, e) =>
        {
            if (viewModel.IsInstalling)
            {
                e.Cancel = true;
                viewModel.CancelCommand.Execute(null);
            }
        };

        Task dialogTask = window.ShowDialog(owner);
        bool result = await viewModel.Completion.Task;
        await dialogTask;
        return result;
    }

    public async Task<bool> ShowProgressAsync(string title, Func<IProgress<ModOperationProgress>, CancellationToken, Task<bool>> operation)
    {
        Window? owner = Owner;
        if (owner == null)
        {
            return false;
        }

        var viewModel = new ProgressDialogViewModel(title);
        var window = new ProgressDialog { DataContext = viewModel };

        using var cancellationTokenSource = new CancellationTokenSource();
        viewModel.CancelRequested += (_, _) => cancellationTokenSource.Cancel();

        window.Closing += (_, e) =>
        {
            if (viewModel.IsRunning)
            {
                e.Cancel = true;
                viewModel.CancelCommand.Execute(null);
            }
        };

        Task dialogTask = window.ShowDialog(owner);
        bool success;
        try
        {
            success = await operation(viewModel.Progress, cancellationTokenSource.Token);
        }
        catch (OperationCanceledException)
        {
            success = false;
        }
        catch (Exception ex)
        {
            _notifications.ShowError($"{title} failed: {ex.Message}");
            success = false;
        }

        viewModel.IsRunning = false;
        window.Close();
        await dialogTask;
        return success;
    }

    public async Task ShowImageAsync(ImageViewerViewModel viewModel)
    {
        Window? owner = Owner;
        if (owner == null)
        {
            return;
        }

        var window = new ImageViewerDialog { DataContext = viewModel };
        viewModel.CloseRequested += (_, _) => window.Close();
        await window.ShowDialog(owner);
    }

    public async Task<string?> PickFolderAsync()
    {
        Window? owner = Owner;
        if (owner == null)
        {
            return null;
        }

        try
        {
            var options = new FolderPickerOpenOptions
            {
                Title = "Select the Constance game folder",
                AllowMultiple = false,
            };
            IReadOnlyList<IStorageFolder> folders = await owner.StorageProvider.OpenFolderPickerAsync(options);
            return folders.FirstOrDefault()?.TryGetLocalPath();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _notifications.ShowError("Folder picker failed: " + ex.Message);
            return null;
        }
    }

    public async Task SetClipboardAsync(string text)
    {
        try
        {
            if (Owner?.Clipboard != null)
            {
                await Owner.Clipboard.SetTextAsync(text);
            }
        }
        catch (Exception ex)
        {
            _notifications.ShowError("Clipboard copy failed: " + ex.Message);
        }
    }

    public void OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return;
        }

        try
        {
            if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            else if (OperatingSystem.IsMacOS())
            {
                Process.Start("open", url);
            }
            else
            {
                Process.Start("xdg-open", url);
            }
        }
        catch (Exception ex)
        {
            _notifications.ShowError("Could not open the link: " + ex.Message);
        }
    }

    public void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            else if (OperatingSystem.IsMacOS())
            {
                Process.Start("open", path);
            }
            else
            {
                Process.Start("xdg-open", path);
            }
        }
        catch (Exception ex)
        {
            _notifications.ShowError("Could not open the folder: " + ex.Message);
        }
    }
}