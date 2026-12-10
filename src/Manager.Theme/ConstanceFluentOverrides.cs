using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace Manager.Theme;

internal static class ConstanceFluentOverrides
{
    private const string MarkerKey = "Constance.FluentOverrides.Installed";

    private const string Background = "#100A13";
    private const string Panel = "#2B1C2D";
    private const string PanelHover = "#3A2A3C";
    private const string PanelPressed = "#201422";
    private const string PanelDisabled = "#241826";
    private const string Border = "#605062";
    private const string BorderHover = "#8A7A8C";
    private const string BorderDisabled = "#403442";
    private const string Accent = "#F9E9D3";
    private const string AccentHover = "#E8D8C2";
    private const string AccentPressed = "#D8C8B2";
    private const string Text = "#F3E9D3";
    private const string TextMuted = "#8A7A8C";
    private const string OnAccent = "#1A1020";

    public static void Install(Application app)
    {
        if (app.Resources is not ResourceDictionary resources)
        {
            return;
        }

        if (resources.ContainsKey(MarkerKey))
        {
            return;
        }

        resources[MarkerKey] = true;
        resources.MergedDictionaries.Add(Build());
    }

    private static ResourceDictionary Build()
    {
        var dictionary = new ResourceDictionary();
        dictionary.ThemeDictionaries[ThemeVariant.Dark] = BuildVariant();
        dictionary.ThemeDictionaries[ThemeVariant.Light] = BuildVariant();
        dictionary.ThemeDictionaries[ThemeVariant.Default] = BuildVariant();
        return dictionary;
    }

    private static ResourceDictionary BuildVariant()
    {
        var dict = new ResourceDictionary();

        dict["ButtonPadding"] = new Thickness(16, 7);
        dict["ControlCornerRadius"] = new CornerRadius(6);

        Set(dict, "ButtonBackground", Panel);
        Set(dict, "ButtonBackgroundPointerOver", PanelHover);
        Set(dict, "ButtonBackgroundPressed", PanelPressed);
        Set(dict, "ButtonBackgroundDisabled", PanelDisabled);
        Set(dict, "ButtonForeground", Text);
        Set(dict, "ButtonForegroundPointerOver", Accent);
        Set(dict, "ButtonForegroundPressed", Text);
        Set(dict, "ButtonForegroundDisabled", TextMuted);
        Set(dict, "ButtonBorderBrush", Border);
        Set(dict, "ButtonBorderBrushPointerOver", BorderHover);
        Set(dict, "ButtonBorderBrushPressed", Border);
        Set(dict, "ButtonBorderBrushDisabled", BorderDisabled);

        Set(dict, "AccentButtonBackground", Accent);
        Set(dict, "AccentButtonBackgroundPointerOver", AccentHover);
        Set(dict, "AccentButtonBackgroundPressed", AccentPressed);
        Set(dict, "AccentButtonBackgroundDisabled", Border);
        Set(dict, "AccentButtonForeground", OnAccent);
        Set(dict, "AccentButtonForegroundPointerOver", OnAccent);
        Set(dict, "AccentButtonForegroundPressed", OnAccent);
        Set(dict, "AccentButtonForegroundDisabled", BorderDisabled);
        Set(dict, "AccentButtonBorderBrush", Accent);
        Set(dict, "AccentButtonBorderBrushPointerOver", AccentHover);
        Set(dict, "AccentButtonBorderBrushPressed", AccentPressed);
        Set(dict, "AccentButtonBorderBrushDisabled", Border);

        Set(dict, "SystemControlBackgroundAccentBrush", Accent);
        Set(dict, "SystemControlForegroundAccentBrush", Accent);
        Set(dict, "SystemControlHighlightAccentBrush", Accent);
        Set(dict, "SystemControlHighlightAltAccentBrush", Accent);
        Set(dict, "SystemControlDisabledAccentBrush", Border);

        Set(dict, "SystemControlHighlightListAccentLowBrush", AccentHover);
        Set(dict, "SystemControlHighlightListAccentMediumBrush", Accent);
        Set(dict, "SystemControlHighlightListAccentHighBrush", Accent);
        Set(dict, "SystemControlHighlightAltListAccentLowBrush", AccentHover);
        Set(dict, "SystemControlHighlightAltListAccentMediumBrush", Accent);
        Set(dict, "SystemControlHighlightAltListAccentHighBrush", Accent);

        Set(dict, "SystemControlBackgroundListMediumBrush", PanelHover);
        Set(dict, "SystemControlBackgroundListLowBrush", PanelPressed);
        Set(dict, "SystemControlForegroundListMediumBrush", Text);
        Set(dict, "SystemControlHighlightListMediumBrush", PanelHover);

        SetColor(dict, "SystemAccentColor", Accent);
        SetColor(dict, "SystemAccentColorDark1", AccentHover);
        SetColor(dict, "SystemAccentColorDark2", AccentPressed);
        SetColor(dict, "SystemAccentColorDark3", "#C8B8A2");
        SetColor(dict, "SystemAccentColorLight1", "#FBF0E2");
        SetColor(dict, "SystemAccentColorLight2", "#FDF4E8");
        SetColor(dict, "SystemAccentColorLight3", "#FEF9F0");

        Set(dict, "CheckBoxCheckBackgroundFillUnchecked", Panel);
        Set(dict, "CheckBoxCheckBackgroundFillUncheckedPointerOver", PanelHover);
        Set(dict, "CheckBoxCheckBackgroundFillUncheckedPressed", PanelPressed);
        Set(dict, "CheckBoxCheckBackgroundFillUncheckedDisabled", PanelDisabled);
        Set(dict, "CheckBoxCheckBackgroundStrokeUnchecked", BorderHover);
        Set(dict, "CheckBoxCheckBackgroundStrokeUncheckedPointerOver", Accent);
        Set(dict, "CheckBoxCheckBackgroundStrokeUncheckedPressed", AccentPressed);
        Set(dict, "CheckBoxCheckBackgroundStrokeUncheckedDisabled", BorderDisabled);
        Set(dict, "CheckBoxCheckBackgroundFillChecked", Accent);
        Set(dict, "CheckBoxCheckBackgroundFillCheckedPointerOver", AccentHover);
        Set(dict, "CheckBoxCheckBackgroundFillCheckedPressed", AccentPressed);
        Set(dict, "CheckBoxCheckBackgroundFillCheckedDisabled", Border);
        Set(dict, "CheckBoxCheckBackgroundStrokeChecked", Accent);
        Set(dict, "CheckBoxCheckBackgroundStrokeCheckedPointerOver", AccentHover);
        Set(dict, "CheckBoxCheckBackgroundStrokeCheckedPressed", AccentPressed);
        Set(dict, "CheckBoxCheckBackgroundStrokeCheckedDisabled", Border);
        Set(dict, "CheckBoxCheckGlyphForegroundChecked", OnAccent);
        Set(dict, "CheckBoxCheckGlyphForegroundCheckedPointerOver", OnAccent);
        Set(dict, "CheckBoxCheckGlyphForegroundCheckedPressed", OnAccent);
        Set(dict, "CheckBoxCheckGlyphForegroundCheckedDisabled", BorderDisabled);
        Set(dict, "CheckBoxForegroundUnchecked", Text);
        Set(dict, "CheckBoxForegroundUncheckedPointerOver", Text);
        Set(dict, "CheckBoxForegroundUncheckedPressed", Text);
        Set(dict, "CheckBoxForegroundUncheckedDisabled", TextMuted);
        Set(dict, "CheckBoxForegroundChecked", Text);
        Set(dict, "CheckBoxForegroundCheckedPointerOver", Text);
        Set(dict, "CheckBoxForegroundCheckedPressed", Text);
        Set(dict, "CheckBoxForegroundCheckedDisabled", TextMuted);

        return dict;
    }

    private static void Set(ResourceDictionary dict, string key, string color) =>
        dict[key] = new SolidColorBrush(Color.Parse(color));

    private static void SetColor(ResourceDictionary dict, string key, string color) =>
        dict[key] = Color.Parse(color);
}
