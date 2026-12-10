using Avalonia;
using Manager.Core.GameData;

namespace Manager.Theme;

public static class ThemeBorderExtensions
{
    // GameAssetBorder is Unity order (left, bottom, right, top); Thickness is (left, top, right, bottom).
    public static Thickness ToThickness(this GameAssetBorder border) =>
        new(border.Left, border.Top, border.Right, border.Bottom);
}