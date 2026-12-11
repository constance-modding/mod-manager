using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Manager.App.ViewModels;

public sealed partial class ImageViewerViewModel : ObservableObject
{
    public ImageViewerViewModel(string title, string? caption)
    {
        Title = title;
        Caption = caption;
    }

    public string Title { get; }

    public string? Caption { get; }

    public bool HasCaption => !string.IsNullOrWhiteSpace(Caption);

    [ObservableProperty]
    private Bitmap? _image;

    [ObservableProperty]
    private bool _isLoading = true;

    public event EventHandler? CloseRequested;

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke(this, EventArgs.Empty);
}
