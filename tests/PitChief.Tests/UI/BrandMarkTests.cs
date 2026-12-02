using Bunit;
using PitChief.UI;
using PitChief.UI.Layout;

namespace PitChief.Tests.UI;

/// <summary>The sidebar's brand: the PitChief mark (SVG) and the "race engineer" subtitle.</summary>
[Collection(UiCollection.Name)]
public sealed class BrandMarkTests : IDisposable
{
    private readonly UiTestContext _ctx = new();

    public void Dispose() => _ctx.Dispose();

    [Fact]
    public void Sidebar_shows_the_svg_mark()
    {
        var cut = _ctx.RenderWithServices<NavMenu>();

        var mark = cut.Find(".brand .mark");
        Assert.NotNull(mark.QuerySelector("svg"));
        Assert.Equal("", mark.TextContent.Trim());
    }

    [Fact]
    public void Subtitle_says_race_engineer()
    {
        var cut = _ctx.RenderWithServices<NavMenu>();
        Assert.Equal("inżynier wyścigowy", cut.Find(".brand small").TextContent);

        _ctx.State.SetCulture(AppState.English);
        cut.Render();

        Assert.Equal("race engineer", cut.Find(".brand small").TextContent);
    }
}
