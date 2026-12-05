using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Foretop.App.Services;

namespace Foretop.App.Tests;

/// <summary>
/// Any installed font can be chosen in Settings, and some have much taller lines than the default font. The pages give
/// two or three lines of text a set height (the figures of Analytics, the rows of Live Battle), so such a font gets the
/// default font's line height: with its own, the last line of a tile was pushed out of it and cut.
/// </summary>
[Collection("App")]
public class FontLinesTests(AppFixture app)
{
    private static double LineHeight(FontFamily family, double size = 20) // the height of one line of text
    {
        var text = new TextBlock { Text = "Ag 123", FontFamily = family, FontSize = size };
        text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return text.DesiredSize.Height;
    }

    [Fact]
    public Task A_font_with_taller_lines_gets_the_line_height_of_the_default_font() => app.OnUi(() =>
    {
        var standard = new FontFamily(FontManager.DefaultFamily);
        Assert.Equal(FontManager.DefaultLineSpacing, standard.LineSpacing, 2); // what the pages are made for

        // Every font of this PC with taller lines (Windows has several: Lucida Sans Unicode, Yu Gothic, Segoe Print).
        var tall = Fonts.SystemFontFamilies.Where(f => f.LineSpacing > FontManager.DefaultLineSpacing + 0.05 && !string.IsNullOrEmpty(f.Source)).ToList();
        foreach (var font in tall)
        {
            var fitted = FontManager.FitLines(font);
            Assert.NotSame(font, fitted);
            Assert.Equal(FontManager.DefaultLineSpacing, fitted.LineSpacing, 3);
            Assert.True(LineHeight(font) > LineHeight(standard), font.Source);                    // as it was: taller than the tiles allow
            Assert.True(Math.Abs(LineHeight(fitted) - LineHeight(standard)) < 0.5, font.Source);  // now: a line as high as the default font's
            Assert.Contains(font.Source, fitted.FamilyMaps[0].Target);                            // still the chosen font's letters
        }
    });

    [Fact]
    public Task A_font_with_lines_no_taller_than_the_default_stays_as_it_is() => app.OnUi(() =>
    {
        var standard = new FontFamily(FontManager.DefaultFamily);
        Assert.Same(standard, FontManager.FitLines(standard));

        // The fonts of the themes (Bahnschrift, Georgia) have lower lines: they keep them.
        foreach (var font in Fonts.SystemFontFamilies.Where(f => f.LineSpacing <= FontManager.DefaultLineSpacing))
            Assert.Same(font, FontManager.FitLines(font));

        // A font already fitted is not wrapped again.
        var once = FontManager.FitLines(new FontFamily { LineSpacing = 2, Baseline = 1.5 });
        Assert.Equal(2, once.LineSpacing);
    });
}
