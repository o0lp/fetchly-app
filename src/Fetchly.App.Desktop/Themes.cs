using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace Fetchly.App.Desktop;

internal sealed record AppTheme(string Name, ThemeVariant Variant, Palette Palette)
{
    public override string ToString() => Name;
}

internal sealed record Palette(
    string Background, string Panel, string Raised, string Line, string InputLine,
    string Text, string Muted, string Accent, string AccentHover, string OnAccent,
    string Pass, string Fail, string FailBackground,
    string JsonKey, string JsonString, string JsonLiteral,
    string Get, string Post, string Put, string Delete);

internal static class Themes
{
    public static readonly IReadOnlyList<AppTheme> All =
    [
        new("Graphite", new ThemeVariant("Graphite", ThemeVariant.Dark), new(
            Background: "#161719", Panel: "#1c1e21", Raised: "#292c31", Line: "#303338", InputLine: "#565c65",
            Text: "#eceded", Muted: "#a3a8af", Accent: "#f5c542", AccentHover: "#ffd666", OnAccent: "#201a05",
            Pass: "#5fce8c", Fail: "#ff7468", FailBackground: "#3a2223",
            JsonKey: "#8cc8ff", JsonString: "#b7dc8a", JsonLiteral: "#f3ad78",
            Get: "#74b9ff", Post: "#f0a35e", Put: "#c6a4ff", Delete: "#ff8fa3")),
        new("Cobalt", new ThemeVariant("Cobalt", ThemeVariant.Light), new(
            Background: "#eef1f4", Panel: "#ffffff", Raised: "#dde3ea", Line: "#d5dbe2", InputLine: "#8791a0",
            Text: "#14171c", Muted: "#56606d", Accent: "#1f45d8", AccentHover: "#1836ad", OnAccent: "#ffffff",
            Pass: "#0c7a43", Fail: "#c4261d", FailBackground: "#fdeeec",
            JsonKey: "#3b4a63", JsonString: "#0c6d5c", JsonLiteral: "#9a4a00",
            Get: "#1f5fbf", Post: "#9a4a00", Put: "#6a3fc0", Delete: "#b3204d")),
        new("Petrol", new ThemeVariant("Petrol", ThemeVariant.Dark), new(
            Background: "#0b2429", Panel: "#103137", Raised: "#1b464f", Line: "#24525b", InputLine: "#5b8a93",
            Text: "#eaf4f3", Muted: "#a3c0c2", Accent: "#ffb38a", AccentHover: "#ffc7a8", OnAccent: "#37170a",
            Pass: "#6fdcb0", Fail: "#ff8a8a", FailBackground: "#4a2b33",
            JsonKey: "#a8d8ff", JsonString: "#bfe3a0", JsonLiteral: "#ffc79a",
            Get: "#8fcbff", Post: "#ffc07a", Put: "#d3b8ff", Delete: "#ff9fb2"))
    ];

    public static AppTheme Find(string? name) => All.FirstOrDefault(theme => theme.Name == name) ?? All[0];

    public static void Register(Application app)
    {
        foreach (var theme in All)
            app.Resources.ThemeDictionaries[theme.Variant] = Resources(theme.Palette);
    }

    private static ResourceDictionary Resources(Palette p)
    {
        var resources = new ResourceDictionary();
        void Brush(string value, params string[] keys)
        {
            var brush = new SolidColorBrush(Color.Parse(value)).ToImmutable();
            foreach (var key in keys) resources[key] = brush;
        }

        Brush(p.Background, "AppBackground");
        Brush(p.Panel, "AppPanel");
        Brush(p.Raised, "AppRaised");
        Brush(p.Line, "AppLine");
        Brush(p.InputLine, "AppInputLine");
        Brush(p.Text, "AppText");
        Brush(p.Muted, "AppMuted");
        Brush(p.Accent, "AppAccent");
        Brush(p.AccentHover, "AppAccentHover");
        Brush(p.OnAccent, "AppOnAccent");
        Brush(p.Pass, "AppPass");
        Brush(p.Fail, "AppFail");
        Brush(p.FailBackground, "AppFailBackground");
        Brush(p.JsonKey, "AppJsonKey");
        Brush(p.JsonString, "AppJsonString");
        Brush(p.JsonLiteral, "AppJsonLiteral");
        Brush(p.Get, "AppGet");
        Brush(p.Post, "AppPost");
        Brush(p.Put, "AppPut");
        Brush(p.Delete, "AppDelete");

        // Fluent control resources, so stock templates follow the palette in every state.
        foreach (var shade in new[] { "", "Dark1", "Dark2", "Dark3", "Light1", "Light2", "Light3" })
            resources["SystemAccentColor" + shade] = Color.Parse(p.Accent);
        Brush(p.Panel, "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused",
            "ComboBoxBackground", "ComboBoxBackgroundPointerOver", "ComboBoxBackgroundPressed",
            "ComboBoxDropDownBackground", "FlyoutPresenterBackground", "ToolTipBackground");
        Brush(p.Background, "TextControlBackgroundDisabled", "ComboBoxBackgroundDisabled");
        Brush(p.InputLine, "TextControlBorderBrush", "ComboBoxBorderBrush", "ComboBoxDropDownBorderBrush",
            "FlyoutBorderThemeBrush", "ToolTipBorderBrush");
        Brush(p.Muted, "TextControlBorderBrushPointerOver", "ComboBoxBorderBrushPointerOver", "ComboBoxBorderBrushPressed",
            "TextControlPlaceholderForeground", "TextControlPlaceholderForegroundPointerOver",
            "TextControlPlaceholderForegroundFocused", "TextControlForegroundDisabled", "ComboBoxForegroundDisabled",
            "ComboBoxDropDownGlyphForeground");
        Brush(p.Line, "TextControlBorderBrushDisabled", "ComboBoxBorderBrushDisabled");
        Brush(p.Accent, "TextControlBorderBrushFocused", "TextControlSelectionHighlightColor");
        Brush(p.Text, "TextControlForeground", "TextControlForegroundPointerOver", "TextControlForegroundFocused",
            "ComboBoxForeground", "ComboBoxItemForeground", "ComboBoxItemForegroundPointerOver",
            "ComboBoxItemForegroundSelected", "ComboBoxItemForegroundSelectedPointerOver", "ToolTipForeground");
        Brush(p.Raised, "ComboBoxItemBackgroundPointerOver", "ComboBoxItemBackgroundSelected",
            "ComboBoxItemBackgroundSelectedPointerOver", "ComboBoxItemBackgroundPressed",
            "ExpanderHeaderBackgroundPointerOver", "ExpanderHeaderBackgroundPressed",
            "MenuFlyoutItemBackgroundPointerOver", "MenuFlyoutItemBackgroundPressed");
        Brush(p.Panel, "ExpanderHeaderBackground", "ExpanderContentBackground", "MenuFlyoutPresenterBackground");
        Brush(p.Line, "ExpanderHeaderBorderBrush", "ExpanderHeaderBorderBrushPointerOver",
            "ExpanderHeaderBorderBrushPressed", "ExpanderContentBorderBrush");
        Brush(p.InputLine, "MenuFlyoutPresenterBorderBrush");
        Brush(p.Accent, "CheckBoxCheckBackgroundFillChecked", "CheckBoxCheckBackgroundFillCheckedPointerOver", "CheckBoxCheckBackgroundFillCheckedPressed",
            "CheckBoxCheckBackgroundStrokeChecked", "CheckBoxCheckBackgroundStrokeCheckedPointerOver", "CheckBoxCheckBackgroundStrokeCheckedPressed");
        Brush(p.OnAccent, "CheckBoxCheckGlyphForegroundChecked", "CheckBoxCheckGlyphForegroundCheckedPointerOver", "CheckBoxCheckGlyphForegroundCheckedPressed");
        Brush(p.Text, "ExpanderHeaderForeground", "ExpanderHeaderForegroundPointerOver", "ExpanderHeaderForegroundPressed",
            "MenuFlyoutItemForeground", "MenuFlyoutItemForegroundPointerOver", "MenuFlyoutItemForegroundPressed");
        Brush(p.Muted, "ExpanderChevronForeground", "ExpanderChevronForegroundPointerOver", "ExpanderChevronForegroundPressed");
        return resources;
    }
}
