using Avalonia;
using Manager.Core.GameData;
using Manager.Theme;

namespace Manager.Core.Tests;

public class ThemeBorderTests
{
    [Fact]
    public void ToThicknessMapsUnityOrderToAvaloniaOrder()
    {
        // GameAssetBorder is (left, bottom, right, top); Thickness is (left, top, right, bottom).
        Thickness thickness = new GameAssetBorder(10, 20, 30, 40).ToThickness();

        Assert.Equal(10, thickness.Left);
        Assert.Equal(40, thickness.Top);
        Assert.Equal(30, thickness.Right);
        Assert.Equal(20, thickness.Bottom);
    }
}
