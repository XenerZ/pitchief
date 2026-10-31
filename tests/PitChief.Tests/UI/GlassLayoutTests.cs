using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using PitChief.Core;
using PitChief.Supervisor;
using PitChief.UI.Layout;
using PitChief.UI.Pages;

namespace PitChief.Tests.UI;

/// <summary>The Liquid Glass shell: custom title bar with window controls, sidebar and the Start page's status orb.</summary>
[Collection(UiCollection.Name)]
public sealed class GlassLayoutTests : IDisposable
{
    private readonly UiTestContext _ctx = new();

    public void Dispose() => _ctx.Dispose();

    [Fact]
    public void Caption_buttons_call_the_window_chrome()
    {
        var cut = _ctx.RenderWithServices<TitleBar>();

        cut.Find("#win-minimize").Click();
        cut.Find("#win-maximize").Click();
        cut.Find("#win-close").Click();

        Assert.Equal(["Minimize", "ToggleMaximize", "Close"], _ctx.WindowChrome.Calls);
    }

    [Fact]
    public void Caption_buttons_have_localized_tooltips()
    {
        var cut = _ctx.RenderWithServices<TitleBar>();

        Assert.Equal("Minimalizuj", cut.Find("#win-minimize").GetAttribute("title"));
        Assert.Equal("Maksymalizuj", cut.Find("#win-maximize").GetAttribute("title"));
        Assert.Equal("Zamknij", cut.Find("#win-close").GetAttribute("title"));
        Assert.Equal("Zamknij", cut.Find("#win-close").GetAttribute("aria-label"));
    }

    [Fact]
    public void Pressing_the_drag_area_drags_and_double_click_toggles_maximize()
    {
        var cut = _ctx.RenderWithServices<TitleBar>();
        var drag = cut.Find("#titlebar-drag");

        drag.MouseDown(new MouseEventArgs { Button = 0, Detail = 1 });
        Assert.Equal(["BeginDrag"], _ctx.WindowChrome.Calls);

        drag.MouseDown(new MouseEventArgs { Button = 0, Detail = 2 });
        Assert.Equal(["BeginDrag", "ToggleMaximize"], _ctx.WindowChrome.Calls);

        drag.MouseDown(new MouseEventArgs { Button = 2, Detail = 1 }); // right button: nothing
        Assert.Equal(["BeginDrag", "ToggleMaximize"], _ctx.WindowChrome.Calls);
    }

    [Fact]
    public async Task Maximize_button_switches_to_restore_when_maximized()
    {
        var cut = _ctx.RenderWithServices<TitleBar>();
        Assert.Equal("maximize", cut.Find("#win-maximize").GetAttribute("data-icon"));

        await Task.Run(() => _ctx.WindowChrome.SetMaximized(true));

        cut.WaitForAssertion(() =>
        {
            var button = cut.Find("#win-maximize");
            Assert.Equal("restore", button.GetAttribute("data-icon"));
            Assert.Equal("Przywróć", button.GetAttribute("title"));
        });

        await Task.Run(() => _ctx.WindowChrome.SetMaximized(false));
        cut.WaitForAssertion(() => Assert.Equal("maximize", cut.Find("#win-maximize").GetAttribute("data-icon")));
    }

    [Fact]
    public async Task Layout_drops_outer_padding_when_maximized()
    {
        var cut = RenderLayout();
        Assert.DoesNotContain("maximized", cut.Find(".window").ClassList);
        Assert.NotNull(cut.Find("#win-close"));

        await Task.Run(() => _ctx.WindowChrome.SetMaximized(true));

        cut.WaitForAssertion(() => Assert.Contains("maximized", cut.Find(".window").ClassList));
    }

    [Fact]
    public async Task Layout_pauses_animations_while_the_window_is_not_active()
    {
        var cut = RenderLayout();
        Assert.DoesNotContain("idle", cut.Find(".window").ClassList);

        await Task.Run(() => _ctx.WindowChrome.SetActive(false));
        cut.WaitForAssertion(() => Assert.Contains("idle", cut.Find(".window").ClassList));

        await Task.Run(() => _ctx.WindowChrome.SetActive(true));
        cut.WaitForAssertion(() => Assert.DoesNotContain("idle", cut.Find(".window").ClassList));
    }

    [Fact]
    public void Right_click_on_the_drag_area_opens_the_system_menu()
    {
        var cut = _ctx.RenderWithServices<TitleBar>();

        cut.Find("#titlebar-drag").ContextMenu();

        Assert.Equal(["ShowSystemMenu"], _ctx.WindowChrome.Calls);
    }

    [Fact]
    public void Nav_links_keep_their_names_when_the_sidebar_shows_icons_only()
    {
        _ctx.Activate();
        var cut = _ctx.RenderWithServices<NavMenu>();

        var links = cut.FindAll("a.nav-link");
        Assert.Equal(["Start", "Diagnostyka"], links.Select(a => a.GetAttribute("aria-label")));
        Assert.Equal(["Start", "Diagnostyka"], links.Select(a => a.GetAttribute("title")));
    }

    [Fact]
    public void Sidebar_shows_upcoming_sections_as_disabled_items_not_links()
    {
        _ctx.Activate();
        var cut = _ctx.RenderWithServices<NavMenu>();

        var soon = cut.FindAll(".nav-link.soon");
        Assert.Equal(3, soon.Count);
        Assert.All(soon, item =>
        {
            Assert.NotEqual("A", item.TagName);
            Assert.Equal("true", item.GetAttribute("aria-disabled"));
            Assert.Contains("wkrótce", item.TextContent);
        });
        Assert.Contains("Na żywo", soon[0].TextContent);
        Assert.Contains("Telemetria", soon[1].TextContent);
        Assert.Contains("Ustawienia", soon[2].TextContent);
        Assert.Equal(["", "diagnostics"], cut.FindAll("a").Select(a => a.GetAttribute("href")));
    }

    [Fact]
    public void Sidebar_status_card_shows_broker_state()
    {
        var cut = RenderLayout();

        Assert.Contains("nie działa", cut.Find("#side-broker").TextContent);
        Assert.Equal("0 /s", cut.Find("#side-mqtt-rate").TextContent.Trim());
        Assert.Contains("stoi", cut.Find("#side-heartbeat").TextContent);
    }

    [Theory]
    [InlineData(SupervisorState.Stopped, "orb-stopped")]
    [InlineData(SupervisorState.Starting, "orb-starting")]
    [InlineData(SupervisorState.Running, "orb-running")]
    [InlineData(SupervisorState.Hung, "orb-error")]
    [InlineData(SupervisorState.Restarting, "orb-starting")]
    [InlineData(SupervisorState.Error, "orb-error")]
    [InlineData(SupervisorState.ForeignRunning, "orb-foreign")]
    public void Status_orb_is_coloured_by_CrewChief_state(SupervisorState state, string expected)
    {
        var request = state is SupervisorState.Stopped or SupervisorState.ForeignRunning ? null : new LaunchRequest("LMU", "PitChief-Spike");
        _ctx.Supervisor.Status = new SupervisorStatus(state, request, null, []);
        _ctx.Activate();

        var cut = _ctx.RenderWithServices<Start>();

        var orb = cut.Find("#status-orb");
        Assert.Contains("orb", orb.ClassList);
        Assert.Contains(expected, orb.ClassList);
        Assert.Single(orb.ClassList, c => c.StartsWith("orb-", StringComparison.Ordinal));
    }

    [Fact]
    public void Hero_shows_the_running_game_and_profile()
    {
        _ctx.Supervisor.Status = new SupervisorStatus(SupervisorState.Running, new LaunchRequest("LMU", "PitChief-Spike"), null, []);
        _ctx.Activate();

        var cut = _ctx.RenderWithServices<Start>();

        Assert.Contains("Le Mans Ultimate", cut.Find("#status-game").TextContent);
        Assert.Contains("PitChief-Spike", cut.Find("#status-profile").TextContent);
    }

    private IRenderedComponent<MainLayout> RenderLayout()
        => _ctx.RenderWithServices<MainLayout>(p => p.Add(l => l.Body, (RenderFragment)(b => b.AddContent(0, "body"))));
}
