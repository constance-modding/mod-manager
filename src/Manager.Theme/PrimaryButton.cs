using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.LogicalTree;
using Avalonia.Media;

namespace Manager.Theme;

public class PrimaryButton : Button
{
    public static readonly StyledProperty<bool> ActiveProperty =
        AvaloniaProperty.Register<PrimaryButton, bool>(nameof(Active), true);

    public bool Active
    {
        get => GetValue(ActiveProperty);
        set => SetValue(ActiveProperty, value);
    }

    private Border? _solid;
    private NineSliceImage? _stroke;

    static PrimaryButton()
    {
        ActiveProperty.Changed.AddClassHandler<PrimaryButton>((button, _) => button.UpdateVisual());
        IsEnabledProperty.Changed.AddClassHandler<PrimaryButton>((button, _) => button.UpdateVisual());
    }

    public PrimaryButton()
    {
        PointerPressed += (_, _) => UpdateVisual();
        PointerReleased += (_, _) => UpdateVisual();
        PointerEntered += (_, _) => UpdateVisual();
        PointerExited += (_, _) => UpdateVisual();
        Loaded += (_, _) => UpdateVisual();
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _solid = e.NameScope.Find<Border>("PART_Solid");
        _stroke = e.NameScope.Find<NineSliceImage>("PART_Stroke");
        UpdateVisual();
    }

    protected override void OnAttachedToLogicalTree(LogicalTreeAttachmentEventArgs e)
    {
        base.OnAttachedToLogicalTree(e);
        if (Application.Current is { } app)
        {
            app.ResourcesChanged += OnResourcesChanged;
        }

        UpdateVisual();
    }

    protected override void OnDetachedFromLogicalTree(LogicalTreeAttachmentEventArgs e)
    {
        if (Application.Current is { } app)
        {
            app.ResourcesChanged -= OnResourcesChanged;
        }

        base.OnDetachedFromLogicalTree(e);
    }

    private void OnResourcesChanged(object? sender, ResourcesChangedEventArgs e) => UpdateVisual();

    private void UpdateVisual()
    {
        Border? solid = _solid;
        NineSliceImage? stroke = _stroke;
        if (solid == null || stroke == null)
        {
            return;
        }

        Application? app = Application.Current;
        IBrush? accent = Resolve<IBrush>(app, ThemeKeys.AccentColor);
        IBrush? panel = Resolve<IBrush>(app, ThemeKeys.PanelColor);
        IBrush? border = Resolve<IBrush>(app, ThemeKeys.BorderColor);
        IBrush? text = Resolve<IBrush>(app, ThemeKeys.TextColor);
        IBrush? onAccent = Resolve<IBrush>(app, ThemeKeys.OnAccentColor);

        solid.BorderThickness = new Thickness(1);
        if (!IsEnabled)
        {
            solid.Background = Resolve<IBrush>(app, "ButtonBackgroundDisabled") ?? panel;
            solid.BorderBrush = Resolve<IBrush>(app, "ButtonBorderBrushDisabled") ?? border;
            Foreground = Resolve<IBrush>(app, "ButtonForegroundDisabled") ?? text;
        }
        else if (Active)
        {
            solid.Background = accent ?? panel;
            solid.BorderBrush = accent ?? border;
            Foreground = onAccent ?? text;
        }
        else
        {
            solid.Background = panel;
            solid.BorderBrush = border;
            Foreground = text;
        }

        string strokeKey = IsPressed
            ? ThemeKeys.ButtonPrimaryPressed
            : ThemeKeys.ButtonPrimaryHover;
        IImage? image = Resolve<IImage>(app, strokeKey);
        if (image != null && Active && IsEnabled && (IsPointerOver || IsPressed))
        {
            stroke.Source = image;
            stroke.IsVisible = true;
        }
        else
        {
            stroke.Source = null;
            stroke.IsVisible = false;
        }
    }

    private static T? Resolve<T>(Application? app, string key)
        where T : class
    {
        if (app == null)
        {
            return null;
        }

        return app.TryGetResource(key, app.ActualThemeVariant, out object? value) && value is T typed
            ? typed
            : null;
    }
}