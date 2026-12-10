using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using ModDb.Models;

namespace Manager.App.ViewModels;

public sealed partial class ModListItemViewModel : ObservableObject
{
    private Bitmap? _icon;
    private bool _isInstalled;
    private bool _hasUpdate;

    public ModListItemViewModel(DatabaseMod mod)
    {
        Mod = mod;
    }

    public DatabaseMod Mod { get; }

    public string Id => Mod.Id;

    public string Name => Mod.Name;

    public string Author => Mod.Author;

    public string? Description => Mod.Description;

    public string DownloadsText => $"{Mod.Downloads:N0} downloads";

    public string? IconUrl => Mod.Icon;

    public bool HasBadge => BadgeText.Length > 0;

    public string BadgeText => (IsInstalled, HasUpdate) switch
    {
        (true, true) => "Update available",
        (true, false) => "Installed",
        (false, true) => "Update available",
        _ => string.Empty,
    };

    public Bitmap? Icon
    {
        get => _icon;
        set
        {
            if (ReferenceEquals(_icon, value))
            {
                return;
            }

            _icon = value;
            OnPropertyChanged(nameof(Icon));
        }
    }

    public bool IsInstalled
    {
        get => _isInstalled;
        set
        {
            if (_isInstalled == value)
            {
                return;
            }

            _isInstalled = value;
            OnPropertyChanged(nameof(IsInstalled));
            OnPropertyChanged(nameof(BadgeText));
            OnPropertyChanged(nameof(HasBadge));
        }
    }

    public bool HasUpdate
    {
        get => _hasUpdate;
        set
        {
            if (_hasUpdate == value)
            {
                return;
            }

            _hasUpdate = value;
            OnPropertyChanged(nameof(HasUpdate));
            OnPropertyChanged(nameof(BadgeText));
            OnPropertyChanged(nameof(HasBadge));
        }
    }
}