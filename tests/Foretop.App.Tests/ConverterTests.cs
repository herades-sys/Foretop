using Foretop.App.Views;

namespace Foretop.App.Tests;

/// <summary>The view converters that several pages share.</summary>
public class ConverterTests
{
    [Theory]
    [InlineData(0.5, 35.0)]
    [InlineData(1.0, 70.0)]
    [InlineData(1.7, 70.0)]  // never past the end of its track
    [InlineData(-0.2, 0.0)]
    public void A_bar_is_its_share_of_the_track_and_stays_inside_it(double ratio, double width) =>
        Assert.Equal(width, RatioToWidth.Instance.Convert(ratio, typeof(double), "70", System.Globalization.CultureInfo.InvariantCulture));

    [Fact]
    public void A_choice_is_checked_when_it_is_the_current_one()
    {
        // One converter for the generated radio buttons of the replay speeds, the analytics metrics and the armour views.
        var c = AllEqual.Instance;
        Assert.Equal(true, c.Convert([10.0, 10.0], typeof(bool), null, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(false, c.Convert([10.0, 20.0], typeof(bool), null, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(false, c.Convert(["Damage"], typeof(bool), null, System.Globalization.CultureInfo.InvariantCulture));
    }
}
