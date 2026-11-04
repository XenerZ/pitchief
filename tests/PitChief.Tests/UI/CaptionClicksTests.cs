using PitChief.UI;

namespace PitChief.Tests.UI;

/// <summary>The title bar's double click, decided from the press times and positions (not the browser's click count).</summary>
public sealed class CaptionClicksTests
{
    private static CaptionClicks Clicks() => new(doubleClickMs: 500, width: 4, height: 4);

    [Fact]
    public void Second_press_soon_and_close_is_a_double_click()
    {
        var clicks = Clicks();

        Assert.False(clicks.Press(1000, 100, 10));
        Assert.True(clicks.Press(1300, 102, 11));
    }

    [Fact]
    public void A_third_press_starts_over()
    {
        var clicks = Clicks();
        clicks.Press(1000, 100, 10);
        clicks.Press(1200, 100, 10);

        Assert.False(clicks.Press(1400, 100, 10));
    }

    [Fact]
    public void A_slow_second_press_is_not_a_double_click()
    {
        var clicks = Clicks();
        clicks.Press(1000, 100, 10);

        Assert.False(clicks.Press(1600, 100, 10));
    }

    [Fact]
    public void A_press_elsewhere_is_not_a_double_click()
    {
        var clicks = Clicks();
        clicks.Press(1000, 100, 10);

        Assert.False(clicks.Press(1200, 110, 10));
    }
}
