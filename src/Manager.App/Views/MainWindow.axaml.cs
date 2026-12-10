using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Manager.App.ViewModels;

namespace Manager.App.Views;

public partial class MainWindow : Window
{
    private bool _closeConfirmed;

    public MainWindow()
    {
        InitializeComponent();
        Closing += OnWindowClosing;
    }

    public MainWindow(ShellViewModel shell)
        : this()
    {
        DataContext = shell;
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DropEvent, OnDrop);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
    }

    private async void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closeConfirmed || DataContext is not ShellViewModel shell || !shell.IsOperationRunning)
        {
            return;
        }

        e.Cancel = true;
        shell.CancelOperations();
        if (await shell.ConfirmCloseWhileRunningAsync())
        {
            _closeConfirmed = true;
            Close();
        }
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer.Contains(DataFormat.File)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        e.DragEffects = DragDropEffects.None;
        if (DataContext is not ShellViewModel shell)
        {
            return;
        }

        IStorageItem[]? files = e.DataTransfer.TryGetFiles();
        if (files == null)
        {
            return;
        }

        var paths = new List<string>();
        foreach (IStorageItem item in files)
        {
            string? path = item.TryGetLocalPath();
            if (path != null)
            {
                paths.Add(path);
            }
        }

        await shell.HandleDroppedFilesAsync(paths);
    }
}
