using Manager.Theme;

namespace Manager.Core.Tests;

public class ThemeMapTests
{
    [Fact]
    public void LoadsEmbeddedThemeMap()
    {
        ThemeMap map = ThemeMap.LoadFromEmbeddedResource();

        Assert.True(map.Roles.Count > 0);
        Assert.NotNull(map["PanelFrame"]);
        Assert.Equal("spr_ui_Frame1_Border", map["PanelFrame"]!.Name);
        Assert.Equal(ThemeAssetKind.Sprite, map["PanelFrame"]!.AssetKind);
        Assert.NotNull(map["TitleFont"]);
        Assert.Equal(ThemeAssetKind.Font, map["TitleFont"]!.AssetKind);
        Assert.All(map.Roles.Values, role => Assert.False(string.IsNullOrEmpty(role.Name)));
    }

    [Fact]
    public void ParsesBorderOverride()
    {
        const string json = """
        {
          "version": 2,
          "roles": {
            "PanelFrame": {
              "name": "SomeSprite",
              "kind": "sprite",
              "source": "a.bundle",
              "pathId": 123,
              "borderOverride": [10, 20, 30, 40]
            }
          }
        }
        """;

        ThemeMap map = ThemeMap.FromJson(json);
        ThemeRoleEntry entry = map["PanelFrame"]!;
        Assert.Equal(123, entry.PathId);
        Assert.Equal("a.bundle", entry.Source);

        Manager.Core.GameData.GameAssetBorder? border = entry.GetBorder();
        Assert.NotNull(border);
        Assert.Equal(10f, border!.Value.Left);
        Assert.Equal(20f, border.Value.Bottom);
        Assert.Equal(30f, border.Value.Right);
        Assert.Equal(40f, border.Value.Top);
    }

    [Fact]
    public void LegacyBorderArrayIsIgnored()
    {
        const string json = """
        {
          "version": 1,
          "roles": {
            "PanelFrame": {
              "name": "SomeSprite",
              "kind": "sprite",
              "border": [10, 20, 30, 40]
            }
          }
        }
        """;

        ThemeMap map = ThemeMap.FromJson(json);
        Assert.Null(map["PanelFrame"]!.GetBorder());
    }

    [Fact]
    public void MissingRoleReturnsNull()
    {
        ThemeMap map = ThemeMap.FromJson("{\"version\":1,\"roles\":{}}");
        Assert.Null(map["DoesNotExist"]);
    }
}
