using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Styling;

namespace Manager.Theme;

public class ConstanceFrame : ContentControl
{
    public static readonly StyledProperty<string?> RoleProperty =
        AvaloniaProperty.Register<ConstanceFrame, string?>(nameof(Role));

    public string? Role
    {
        get => GetValue(RoleProperty);
        set => SetValue(RoleProperty, value);
    }

    static ConstanceFrame()
    {
        RoleProperty.Changed.AddClassHandler<ConstanceFrame>((frame, _) => frame.UpdateBackground());
    }

    private NineSliceImage? _image;

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _image = e.NameScope.Find<NineSliceImage>("PART_Image");
        UpdateBackground();
    }

    protected override void OnAttachedToLogicalTree(LogicalTreeAttachmentEventArgs e)
    {
        base.OnAttachedToLogicalTree(e);
        if (Application.Current is { } app)
        {
            app.ResourcesChanged += OnApplicationResourcesChanged;
        }

        UpdateBackground();
    }

    protected override void OnDetachedFromLogicalTree(LogicalTreeAttachmentEventArgs e)
    {
        if (Application.Current is { } app)
        {
            app.ResourcesChanged -= OnApplicationResourcesChanged;
        }

        base.OnDetachedFromLogicalTree(e);
    }

    private void OnApplicationResourcesChanged(object? sender, ResourcesChangedEventArgs e) => UpdateBackground();

    public void Refresh() => UpdateBackground();

    private void UpdateBackground()
    {
        NineSliceImage? image = _image;
        if (image == null)
        {
            return;
        }

        string? role = Role;
        IImage? bitmap = null;
        Thickness border = new(0);

        if (role != null && Application.Current is { } app)
        {
            ThemeVariant theme = app.ActualThemeVariant;
            if (app.TryGetResource(ThemeKeys.ImageKeyForRole(role), theme, out object? imageValue) && imageValue is IImage loaded)
            {
                bitmap = loaded;
            }

            if (app.TryGetResource(ThemeKeys.BorderKeyForRole(role), theme, out object? borderValue) && borderValue is Thickness borderThickness)
            {
                border = borderThickness;
            }
        }

        if (bitmap != null)
        {
            image.Source = bitmap;
            image.Border = border;
            image.IsVisible = true;
        }
        else
        {
            image.Source = null;
            image.IsVisible = false;
        }
    }
}
