using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Foretop.App.ViewModels;
using Foretop.Core.Api;
using Foretop.Core.Clans;
using Foretop.Core.Stats;

namespace Foretop.App.Tests;

/// <summary>Clan tags in the colour of the clan's Clan Battles league: the brushes, every theme's colours, the row.</summary>
[Collection("App")]
public class ClanLeagueColourTests(AppFixture app)
{
    private static readonly string[] Keys = ["LeagueHurricane", "LeagueTyphoon", "LeagueStorm", "LeagueGale", "LeagueSquall"];

    [Fact]
    public Task A_tag_takes_the_colour_of_its_league_and_stays_dim_without_one() => app.OnUi(() =>
    {
        var c = new ClanLeagueBrushConverter();
        Brush Of(object? league) => (Brush)c.Convert(league, typeof(Brush), null, CultureInfo.InvariantCulture);

        foreach (var league in Enum.GetValues<ClanLeague>())
            Assert.Same(RatingBrushConverter.Res("League" + league), Of(league));
        Assert.Same(RatingBrushConverter.Res("TextDim"), Of(null));
        Assert.Same(RatingBrushConverter.Res("TextDim"), Of((ClanLeague)9)); // a league Foretop does not know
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
    public Task Every_theme_has_five_league_colours_that_can_be_read_on_every_row(string file) => app.OnUi(() =>
    {
        var asm = typeof(App).Assembly.GetName().Name;
        var palette = new ResourceDictionary { Source = new Uri($"/{asm};component/Themes/Colors.{file}.xaml", UriKind.Relative) };
        Color Of(string key) => Assert.IsType<SolidColorBrush>(palette[key]).Color;

        var leagues = Keys.Select(Of).ToList();
        Assert.Equal(5, leagues.Distinct().Count());
        Assert.DoesNotContain(Of("TextDim"), leagues); // a league is never the colour of "no league"
        foreach (var key in Keys)
            foreach (var row in new[] { "Panel", "AltRow", "RowHover", "RowSelected", "SelfRow" })
                Assert.True(Contrast(Of(key), Of(row)) >= 4.5, $"{file}: {key} on {row} is {Contrast(Of(key), Of(row)):0.00}:1");
    });

    [Fact]
    public Task The_dark_themes_show_the_colours_of_the_game() => app.OnUi(() =>
    {
        var asm = typeof(App).Assembly.GetName().Name;
        foreach (var file in new[] { "Dark", "Steel", "CIC", "NavyGold", "Wardroom", "NeonChristmas" })
        {
            var palette = new ResourceDictionary { Source = new Uri($"/{asm};component/Themes/Colors.{file}.xaml", UriKind.Relative) };
            foreach (var (key, colour) in Keys.Zip(["#cda4ff", "#bee7bd", "#e3d6a0", "#cce4e4", "#cc9966"]))
            {
                Assert.Equal((Color)ColorConverter.ConvertFromString(colour), ((SolidColorBrush)palette[key]).Color);
                Assert.Equal(key, "League" + ClanLeagues.FromColour(colour)); // the same colours the league is read from
            }
        }
    });

    [Fact]
    public void The_row_names_the_league_in_its_tooltip()
    {
        var inClan = new PlayerRowViewModel(new PlayerSummary { Name = "Bob", ShipId = 1, ClanTag = "TAG", ClanLeague = ClanLeague.Typhoon }, null, Region.Eu);
        Assert.Equal(ClanLeague.Typhoon, inClan.ClanLeague);
        Assert.Contains("[TAG] plays Clan Battles in the Typhoon League", inClan.Tooltip);

        var noLeague = new PlayerRowViewModel(new PlayerSummary { Name = "Cleo", ShipId = 1, ClanTag = "TAG" }, null, Region.Eu);
        Assert.Null(noLeague.ClanLeague);
        Assert.DoesNotContain("Clan Battles", noLeague.Tooltip);

        // A league without a tag (the tag is hidden for screenshots, or was never loaded) colours nothing.
        var noTag = new PlayerRowViewModel(new PlayerSummary { Name = "Dan", ShipId = 1, ClanLeague = ClanLeague.Typhoon }, null, Region.Eu);
        Assert.Null(noTag.ClanLeague);
    }

    /// <summary>WCAG 2 contrast ratio of two opaque colours.</summary>
    private static double Contrast(Color a, Color b)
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
