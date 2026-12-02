using Bunit;
using Microsoft.AspNetCore.Components;
using PitChief.UI.Layout;
using PitChief.UI.Pages;

namespace PitChief.Tests.UI;

/// <summary>The Start page: PitChief's own spotter, nothing of CrewChief.</summary>
[Collection(UiCollection.Name)]
public sealed class StartPageTests : IDisposable
{
    private readonly UiTestContext _ctx = new();

    public void Dispose() => _ctx.Dispose();

    [Fact]
    public void Shows_the_own_spotter_and_nothing_of_crewchief()
    {
        var cut = _ctx.RenderWithServices<Start>();

        Assert.NotNull(cut.Find("#own-spotter-card"));
        Assert.Empty(cut.FindAll("#onboarding"));
        Assert.Empty(cut.FindAll("#start-button"));
        Assert.DoesNotContain("CrewChief", cut.Markup, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Switching_language_changes_texts()
    {
        _ctx.SaveSettings(_ctx.SettingsStore.Load() with { OwnSpotter = true });
        var cut = _ctx.RenderWithServices<MainLayout>(p => p.Add(l => l.Body, (RenderFragment)(b =>
        {
            b.OpenComponent<Start>(0);
            b.CloseComponent();
        })));
        Assert.Equal("Wyłącz", cut.Find("#own-spotter-toggle").TextContent.Trim());

        cut.Find("#lang-en").Click();

        cut.WaitForAssertion(() => Assert.Equal("Turn off", cut.Find("#own-spotter-toggle").TextContent.Trim()));
        Assert.Equal("en", _ctx.SettingsStore.Load().Language);
        Assert.Equal("en", System.Globalization.CultureInfo.DefaultThreadCurrentUICulture?.Name);

        cut.Find("#lang-pl").Click();
        cut.WaitForAssertion(() => Assert.Equal("Wyłącz", cut.Find("#own-spotter-toggle").TextContent.Trim()));
    }
}
