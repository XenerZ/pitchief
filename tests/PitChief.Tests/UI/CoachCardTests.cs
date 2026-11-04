using Bunit;
using PitChief.Telemetry.Analysis;
using PitChief.UI.Components;

namespace PitChief.Tests.UI;

[Collection(UiCollection.Name)]
public sealed class CoachCardTests : IDisposable
{
    private readonly UiTestContext _ctx = new();

    public void Dispose() => _ctx.Dispose();

    [Fact]
    public void Clicking_a_hint_zooms_to_its_corner()
    {
        (double From, double To)? picked = null;
        IReadOnlyList<CoachHint> hints = [new CoachHint(3, null, 0.21, CoachRule.BrakeLater, 12, 900, 1100)];
        var cut = _ctx.RenderWithServices<CoachCard>(p => p.Add(x => x.Hints, hints).Add(x => x.OnPick, r => picked = r));

        var hint = cut.Find("#coach-card .coach-hint");
        Assert.Contains("12", hint.TextContent);
        hint.Click();

        Assert.Equal((900.0, 1100.0), picked);
    }

    [Fact]
    public void Without_hints_the_card_says_so()
    {
        var cut = _ctx.RenderWithServices<CoachCard>(p => p.Add(x => x.Hints, (IReadOnlyList<CoachHint>)[]));

        Assert.Empty(cut.FindAll(".coach-hint"));
        Assert.NotNull(cut.Find("#coach-card .hint"));
    }
}
