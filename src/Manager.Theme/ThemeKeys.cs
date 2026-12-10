namespace Manager.Theme;

public static class ThemeKeys
{
    public const string WindowBackground = "Constance.WindowBackground";
    public const string PanelFrame = "Constance.PanelFrame";
    public const string PanelBackdrop = "Constance.PanelBackdrop";
    public const string CardFrame = "Constance.CardFrame";
    public const string Dialog = "Constance.Dialog";

    public const string ButtonPrimaryNormal = "Constance.ButtonPrimaryNormal";
    public const string ButtonPrimaryHover = "Constance.ButtonPrimaryHover";
    public const string ButtonPrimaryPressed = "Constance.ButtonPrimaryPressed";
    public const string ButtonPrimaryDisabled = "Constance.ButtonPrimaryDisabled";
    public const string ButtonSecondaryNormal = "Constance.ButtonSecondaryNormal";
    public const string ButtonSecondaryHover = "Constance.ButtonSecondaryHover";
    public const string ButtonSecondaryPressed = "Constance.ButtonSecondaryPressed";
    public const string ButtonSecondaryDisabled = "Constance.ButtonSecondaryDisabled";

    public const string ListRowNormal = "Constance.ListRowNormal";
    public const string ListRowSelected = "Constance.ListRowSelected";

    public const string Separator = "Constance.Separator";

    public const string CheckboxOn = "Constance.CheckboxOn";
    public const string CheckboxOff = "Constance.CheckboxOff";

    public const string ScrollbarThumb = "Constance.ScrollbarThumb";
    public const string ScrollbarTrack = "Constance.ScrollbarTrack";

    public const string Logo = "Constance.Logo";

    public const string WindowBackgroundBorder = WindowBackground + ".Border";
    public const string PanelFrameBorder = PanelFrame + ".Border";
    public const string PanelBackdropBorder = PanelBackdrop + ".Border";
    public const string CardFrameBorder = CardFrame + ".Border";
    public const string DialogBorder = Dialog + ".Border";
    public const string ButtonPrimaryNormalBorder = ButtonPrimaryNormal + ".Border";
    public const string ButtonPrimaryHoverBorder = ButtonPrimaryHover + ".Border";
    public const string ButtonPrimaryPressedBorder = ButtonPrimaryPressed + ".Border";
    public const string ButtonPrimaryDisabledBorder = ButtonPrimaryDisabled + ".Border";
    public const string ButtonSecondaryNormalBorder = ButtonSecondaryNormal + ".Border";
    public const string ButtonSecondaryHoverBorder = ButtonSecondaryHover + ".Border";
    public const string ButtonSecondaryPressedBorder = ButtonSecondaryPressed + ".Border";
    public const string ButtonSecondaryDisabledBorder = ButtonSecondaryDisabled + ".Border";
    public const string ListRowNormalBorder = ListRowNormal + ".Border";
    public const string ListRowSelectedBorder = ListRowSelected + ".Border";
    public const string SeparatorBorder = Separator + ".Border";
    public const string CheckboxOnBorder = CheckboxOn + ".Border";
    public const string CheckboxOffBorder = CheckboxOff + ".Border";
    public const string ScrollbarThumbBorder = ScrollbarThumb + ".Border";
    public const string ScrollbarTrackBorder = ScrollbarTrack + ".Border";
    public const string LogoBorder = Logo + ".Border";

    public const string TitleFont = "Constance.TitleFont";
    public const string BodyFont = "Constance.BodyFont";
    public const string TitleFontWeight = "Constance.TitleFontWeight";

    public const string AccentColor = "Constance.AccentColor";
    public const string BackgroundColor = "Constance.BackgroundColor";
    public const string PanelColor = "Constance.PanelColor";
    public const string BorderColor = "Constance.BorderColor";
    public const string TextColor = "Constance.TextColor";
    public const string OnAccentColor = "Constance.OnAccentColor";
    public const string PaneColor = "Constance.PaneColor";

    public static string ImageKeyForRole(string role) => "Constance." + role;

    public static string BorderKeyForRole(string role) => "Constance." + role + ".Border";
}