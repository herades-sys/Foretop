using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Foretop.Core.Stats;

namespace Foretop.App.Tests;

/// <summary>Win rate and Personal Rating in six colours: the converter and every theme's palette.</summary>
[Collection("App")]
public class RatingColourTests(AppFixture app)
{
    private static readonly string[] Keys = ["RateRed", "RateOrange", "RateYellow", "RateGreen", "RateTeal", "RatePurple"];

    [Fact]
    public Task A_value_takes_the_colour_of_its_step() => app.OnUi(() =>
    {
        var c = new RatingBrushConverter();
        Brush Of(object? value, string metric) => (Brush)c.Convert(value, typeof(Brush), metric, CultureInfo.InvariantCulture);

        Assert.Equal(Keys, Enum.GetValues<RatingStep>().Select(RatingBrushConverter.Key));
        foreach (var (value, key) in new[] { 45.0, 47, 50, 53, 57, 61 }.Zip(Keys))
            Assert.Same(RatingBrushConverter.Res(key), Of(value, "wr"));
        foreach (var (value, key) in new[] { 700.0, 900, 1200, 1500, 1800, 2200 }.Zip(Keys))
            Assert.Same(RatingBrushConverter.Res(key), Of(value, "pr"));
        foreach (var (value, key) in new[] { 0.5, 0.8, 1.0, 1.2, 1.4, 1.6 }.Zip(Keys))
            Assert.Same(RatingBrushConverter.Res(key), Of(value, "ratio"));
    });

    [Fact]
    public Task Without_a_value_nothing_is_coloured() => app.OnUi(() =>
    {
        var c = new RatingBrushConverter();
        Assert.Same(RatingBrushConverter.Res("TextDim"), c.Convert(null, typeof(Brush), "wr", CultureInfo.InvariantCulture));
        Assert.Same(RatingBrushConverter.Res("TextDim"), c.Convert(double.NaN, typeof(Brush), "pr", CultureInfo.InvariantCulture));
        Assert.Same(RatingBrushConverter.Res("TextDim"), RatingBrushConverter.For(null, "ratio"));
    });

    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    [InlineData("Steel")]
    [InlineData("ChartRoom")]
    [InlineData("CIC")]
    [InlineData("NavyGold")]
    [InlineData("Wardroom")]
    [InlineData("NeonChristmas")]
    public Task Every_theme_has_six_rating_colours_that_can_be_read_on_every_row(string file) => app.OnUi(() =>
    {
        var asm = typeof(App).Assembly.GetName().Name;
        var palette = new ResourceDictionary { Source = new Uri($"/{asm};component/Themes/Colors.{file}.xaml", UriKind.Relative) };
        Color Of(string key) => Assert.IsType<SolidColorBrush>(palette[key]).Color;

        Assert.Equal(6, Keys.Select(Of).Distinct().Count());
        foreach (var key in Keys)
            foreach (var row in new[] { "Panel", "AltRow", "RowHover", "RowSelected", "SelfRow" })
                Assert.True(Contrast(Of(key), Of(row)) >= 4.5, $"{file}: {key} on {row} is {Contrast(Of(key), Of(row)):0.00}:1");
    });

    /// <summary>WCAG 2 contrast ratio of two opaque colours.</summary>
    internal static double Contrast(Color a, Color b)
    {
        static double Lum(Color c)
        {
            static double F(byte v)
            {
                var s = v / 255.0;
                return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * F(c.R) + 0.7152 * F(c.G) + 0.0722 * F(c.B);
        }
        var (la, lb) = (Lum(a), Lum(b));
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }
}
