using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Data;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Layout;
using Avalonia.Media;
using Manager.Theme;

namespace Manager.App.Controls;

public sealed class ModIcon : Border
{
    public static readonly StyledProperty<IImage?> SourceProperty =
        AvaloniaProperty.Register<ModIcon, IImage?>(nameof(Source));

    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly Viewbox _placeholder;

    static ModIcon()
    {
        SourceProperty.Changed.AddClassHandler<ModIcon>((icon, _) => icon.UpdateSource());
    }

    public ModIcon()
    {
        Width = 32;
        Height = 32;
        CornerRadius = new CornerRadius(6);
        BorderThickness = new Thickness(1);
        ClipToBounds = true;
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalAlignment = HorizontalAlignment.Left;

        this[!BackgroundProperty] = new DynamicResourceExtension(ThemeKeys.PanelColor);
        this[!BorderBrushProperty] = new DynamicResourceExtension(ThemeKeys.BorderColor);

        var glyph = new Path
        {
            Data = Geometry.Parse("M12,3 L20,7.5 L20,16.5 L12,21 L4,16.5 L4,7.5 Z M4,7.5 L12,12 L20,7.5 M12,12 L12,21"),
            StrokeThickness = 1.5,
            StrokeJoin = PenLineJoin.Round,
            Width = 24,
            Height = 24,
            Stretch = Stretch.None,
        };
        glyph[!Shape.StrokeProperty] = new DynamicResourceExtension(ThemeKeys.TextColor);

        _placeholder = new Viewbox
        {
            Child = glyph,
            Width = 20,
            Height = 20,
            Opacity = 0.5,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        Child = new Panel { Children = { _placeholder, _image } };
    }

    public IImage? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    private void UpdateSource()
    {
        _image.Source = Source;
        _placeholder.IsVisible = Source == null;
    }
}
