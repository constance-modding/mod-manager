using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Manager.Theme;

public class NineSliceImage : Control
{
    private const double MaxAspectRatio = 1.6;
    private const double SmallPaneLimit = 240;

    public static readonly StyledProperty<IImage?> SourceProperty =
        AvaloniaProperty.Register<NineSliceImage, IImage?>(nameof(Source));

    public static readonly StyledProperty<Thickness> BorderProperty =
        AvaloniaProperty.Register<NineSliceImage, Thickness>(nameof(Border), new Thickness(0));

    public static readonly StyledProperty<double> ScaleProperty =
        AvaloniaProperty.Register<NineSliceImage, double>(nameof(Scale), 1.0);

    static NineSliceImage()
    {
        AffectsRender<NineSliceImage>(SourceProperty, BorderProperty, ScaleProperty);
        AffectsMeasure<NineSliceImage>(SourceProperty, ScaleProperty);
    }

    public IImage? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public Thickness Border
    {
        get => GetValue(BorderProperty);
        set => SetValue(BorderProperty, value);
    }

    public double Scale
    {
        get => GetValue(ScaleProperty);
        set => SetValue(ScaleProperty, value);
    }

    // Decorative stretch overlay: it fills its parent, so it must not dictate layout size.
    protected override Size MeasureOverride(Size availableSize) => default;

    public override void Render(DrawingContext context)
    {
        IImage? source = Source;
        if (source == null)
        {
            return;
        }

        double sw = source.Size.Width;
        double sh = source.Size.Height;
        double dw = Bounds.Width;
        double dh = Bounds.Height;
        if (sw <= 0 || sh <= 0 || dw <= 0 || dh <= 0)
        {
            return;
        }

        // Wide or tall destinations smear the decorative corners, so the caller's
        // palette background shows through instead of a stretched sprite.
        if (Math.Max(dw, dh) / Math.Min(dw, dh) > MaxAspectRatio || Math.Min(dw, dh) > SmallPaneLimit)
        {
            return;
        }

        double scale = Scale <= 0 ? 1.0 : Scale;

        (double scaleX, double scaleY) = SourceScaleFactors(source);

        double sl = Math.Clamp(Border.Left * scaleX, 0, sw);
        double st = Math.Clamp(Border.Top * scaleY, 0, sh);
        double sr = Math.Clamp(Border.Right * scaleX, 0, sw);
        double sb = Math.Clamp(Border.Bottom * scaleY, 0, sh);
        if (sl + sr > sw)
        {
            double f = sw / (sl + sr);
            sl *= f;
            sr *= f;
        }

        if (st + sb > sh)
        {
            double f = sh / (st + sb);
            st *= f;
            sb *= f;
        }

        double dl = Math.Clamp(Border.Left * scale, 0, dw);
        double dt = Math.Clamp(Border.Top * scale, 0, dh);
        double dr = Math.Clamp(Border.Right * scale, 0, dw);
        double db = Math.Clamp(Border.Bottom * scale, 0, dh);
        if (dl + dr > dw)
        {
            double f = dw / (dl + dr);
            dl *= f;
            dr *= f;
        }

        if (dt + db > dh)
        {
            double f = dh / (dt + db);
            dt *= f;
            db *= f;
        }

        double scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        double x1 = Snap(dl, scaling);
        double x2 = Snap(dw - dr, scaling);
        double y1 = Snap(dt, scaling);
        double y2 = Snap(dh - db, scaling);

        double cw = dw - dl - dr;
        double ch = dh - dt - db;
        double isw = sw - sl - sr;
        double ish = sh - st - sb;

        DrawRegion(context, source, 0, 0, sl, st, 0, 0, x1, y1);
        DrawRegion(context, source, sl, 0, isw, st, x1, 0, x2 - x1, y1);
        DrawRegion(context, source, sw - sr, 0, sr, st, x2, 0, dw - x2, y1);

        DrawRegion(context, source, 0, st, sl, ish, 0, y1, x1, y2 - y1);
        DrawRegion(context, source, sl, st, isw, ish, x1, y1, x2 - x1, y2 - y1);
        DrawRegion(context, source, sw - sr, st, sr, ish, x2, y1, dw - x2, y2 - y1);

        DrawRegion(context, source, 0, sh - sb, sl, sb, 0, y2, x1, dh - y2);
        DrawRegion(context, source, sl, sh - sb, isw, sb, x1, y2, x2 - x1, dh - y2);
        DrawRegion(context, source, sw - sr, sh - sb, sr, sb, x2, y2, dw - x2, dh - y2);
    }

    private static (double X, double Y) SourceScaleFactors(IImage source)
    {
        if (source is Bitmap bitmap && bitmap.PixelSize.Width > 0 && bitmap.PixelSize.Height > 0)
        {
            return (source.Size.Width / bitmap.PixelSize.Width, source.Size.Height / bitmap.PixelSize.Height);
        }

        return (1.0, 1.0);
    }

    private static double Snap(double value, double scaling) =>
        scaling <= 0 ? value : Math.Round(value * scaling) / scaling;

    private static void DrawRegion(DrawingContext context, IImage source,
        double sx, double sy, double sw, double sh,
        double dx, double dy, double dw, double dh)
    {
        if (sw <= 0 || sh <= 0 || dw <= 0 || dh <= 0)
        {
            return;
        }

        context.DrawImage(source, new Rect(sx, sy, sw, sh), new Rect(dx, dy, dw, dh));
    }
}
