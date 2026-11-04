using Bunit;
using PitChief.UI.Components;

namespace PitChief.Tests.UI;

/// <summary>The player under the racing line map: play / pause, slider, speed, back to start (like go-fast).</summary>
[Collection(UiCollection.Name)]
public sealed class LapPlayerTests : IDisposable
{
    private readonly UiTestContext _ctx = new();
    private double _time;
    private bool _playing;

    public void Dispose() => _ctx.Dispose();

    private IRenderedComponent<LapPlayer> Render(double time = 0)
    {
        _time = time;
        return _ctx.RenderWithServices<LapPlayer>(p => p
            .Add(x => x.Duration, 62.0)
            .Add(x => x.Time, time)
            .Add(x => x.OnTimeChanged, t => _time = t)
            .Add(x => x.OnPlayingChanged, on => _playing = on));
    }

    [Fact]
    public void Slider_seeks_without_playing()
    {
        var cut = Render();

        cut.Find("#player-slider").Input("23.5");

        Assert.Equal(23.5, _time, 3);
        Assert.False(cut.Instance.Playing);
    }

    [Fact]
    public void Playing_advances_the_time_at_the_chosen_speed()
    {
        var cut = Render(10);

        cut.Find("#player-play").Click();
        Assert.True(_playing);
        cut.InvokeAsync(() => cut.Instance.Advance(2));
        Assert.Equal(12, _time, 3);

        cut.Render(p => p.Add(x => x.Time, _time));
        cut.Find("#player-speed").Change("2");
        cut.InvokeAsync(() => cut.Instance.Advance(1));
        Assert.Equal(14, _time, 3);
    }

    [Fact]
    public void Pause_keeps_the_position()
    {
        var cut = Render(10);
        cut.Find("#player-play").Click();
        cut.Find("#player-play").Click();

        cut.InvokeAsync(() => cut.Instance.Advance(5));

        Assert.False(_playing);
        Assert.Equal(10, _time, 3);
    }

    [Fact]
    public void Playing_stops_at_the_end_of_the_lap_and_plays_again_from_the_start()
    {
        var cut = Render(61);
        cut.Find("#player-play").Click();

        cut.InvokeAsync(() => cut.Instance.Advance(5));

        Assert.Equal(62, _time, 3);
        Assert.False(cut.Instance.Playing);

        cut.Render(p => p.Add(x => x.Time, 62.0));
        cut.Find("#player-play").Click();
        Assert.Equal(0, _time, 3);
        Assert.True(cut.Instance.Playing);
    }

    [Fact]
    public void Start_button_goes_back_to_the_line()
    {
        var cut = Render(30);

        cut.Find("#player-start").Click();

        Assert.Equal(0, _time, 3);
    }

    [Fact]
    public void Time_label_shows_the_position_and_the_lap()
    {
        var cut = Render(23.4);

        Assert.Equal("0:23.4 / 1:02.0", cut.Find("#player-time").TextContent.Trim());
    }
}
