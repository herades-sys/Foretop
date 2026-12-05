using System.Windows;
using System.Windows.Media;

namespace Foretop.App.Services;

/// <summary>A font the user can pick; Name is null for Foretop's default.</summary>
public sealed record FontOption(string? Name, string Label, FontFamily Family)
{
    public override string ToString() => Label;
}

/// <summary>A text size choice; shown as "125 %".</summary>
public sealed record ScaleOption(double Value)
{
    public override string ToString() => (Value * 100).ToString("0", System.Globalization.CultureInfo.CurrentCulture) + " %";
}

/// <summary>
/// The interface font: the <c>UiFont</c> resource, which the window and every TextBlock use through DynamicResource,
/// so a change shows at once. Numbers in fixed-width places keep <c>NumFont</c>.
/// </summary>
public static class FontManager
{
    public const string DefaultFamily = "Segoe UI Variable Text, Segoe UI";

    /// <summary>Interface sizes offered in Settings (the whole interface scales, so nothing gets cut off or crowded).</summary>
    public static IReadOnlyList<ScaleOption> TextScales { get; } = [new(0.9), new(1.0), new(1.1), new(1.25), new(1.5)];

    /// <summary>Raised after the interface font changed (text widths change: tables fit their columns again).</summary>
    public static event Action? Changed;

    public static void Apply(string? family)
    {
        if (Application.Current is null) return;
        try { ApplyCore(family); }
        finally { Changed?.Invoke(); }
    }

    private static void ApplyCore(string? family)
    {
        // "Default" = the theme's fonts (a theme may set a heading font of its own); a font chosen in Settings is used everywhere.
        var res = Application.Current.Resources;
        if (string.IsNullOrWhiteSpace(family))
        {
            res["UiFont"] = FitLines(res["ThemeFontUi"] as FontFamily ?? new FontFamily(DefaultFamily));
            res["HeadingFont"] = res["ThemeFontHeading"] is FontFamily heading ? FitLines(heading) : res["UiFont"];
        }
        else
        {
            res["UiFont"] = FitLines(new FontFamily(family));
            res["HeadingFont"] = res["UiFont"];
        }
    }

    /// <summary>The line height and the baseline of the default font, in ems: what the tiles, rows and cards are made for.</summary>
    internal const double DefaultLineSpacing = 1.33, DefaultBaseline = 1.079;

    /// <summary>
    /// A font with taller lines than the default font (Yu Gothic, Lucida Sans Unicode and many others; any installed
    /// font can be chosen) gets the default font's line height: the same letters, without the extra space above and
    /// below them. The pages give two or three lines of text a set height, so with taller lines the last line of a
    /// tile was pushed out of it and cut. A font with lower lines is left as it is.
    /// </summary>
    internal static FontFamily FitLines(FontFamily family)
    {
        if (family.LineSpacing <= DefaultLineSpacing + 0.005 || string.IsNullOrEmpty(family.Source)) return family;
        // A composite font: the letters of the chosen font (the default font for those it lacks), with lines of its own.
        var fitted = new FontFamily { LineSpacing = DefaultLineSpacing, Baseline = DefaultBaseline };
        fitted.FamilyMaps.Add(new FontFamilyMap { Target = family.Source + ", " + DefaultFamily });
        return fitted;
    }

    public static double ClampScale(double scale) => scale is >= 0.8 and <= 2.0 ? scale : 1.0;

    /// <summary>
    /// The text size for everything outside the main window's own content: tooltips, right-click menus, the message
    /// box and the startup window take <c>UiScaleTransform</c> from the application's resources. A list that opens
    /// from a control (a drop-down, the column list of Live Battle) must not take it: WPF gives a Popup in the tree of
    /// a scaled window that window's scale already, and with both such a list was 225 % at a text size of 150 %.
    /// </summary>
    public static void ApplyScale(double scale)
    {
        if (Application.Current is null) return;
        var s = ClampScale(scale);
        var transform = new ScaleTransform(s, s);
        transform.Freeze();
        Application.Current.Resources["UiScaleTransform"] = transform;
    }

    /// <summary>Foretop's default first, then every installed font by name.</summary>
    public static IReadOnlyList<FontOption> InstalledFonts()
    {
        var list = new List<FontOption> { new(null, "Default (Segoe UI)", new FontFamily(DefaultFamily)) };
        var lang = System.Windows.Markup.XmlLanguage.GetLanguage(System.Globalization.CultureInfo.CurrentUICulture.IetfLanguageTag);
        foreach (var f in Fonts.SystemFontFamilies)
        {
            var name = f.FamilyNames.TryGetValue(lang, out var local) ? local : f.Source;
            if (!string.IsNullOrWhiteSpace(name)) list.Add(new FontOption(f.Source, name, f));
        }
        return [list[0], .. list.Skip(1).DistinctBy(o => o.Label, StringComparer.OrdinalIgnoreCase).OrderBy(o => o.Label, StringComparer.CurrentCultureIgnoreCase)];
    }
}
