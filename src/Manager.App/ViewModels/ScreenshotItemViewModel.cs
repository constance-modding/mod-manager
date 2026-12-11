using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using ModDb.Models;

namespace Manager.App.ViewModels;

public sealed partial class ScreenshotItemViewModel : ObservableObject
{
    public ScreenshotItemViewModel(ModMetaImage image)
    {
        Image = image;
    }

    public ModMetaImage Image { get; }

    [ObservableProperty]
    private Bitmap? _thumbnail;
}
