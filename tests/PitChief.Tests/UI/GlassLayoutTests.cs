using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using PitChief.UI.Layout;
using PitChief.UI.Pages;

namespace PitChief.Tests.UI;

/// <summary>The graphite shell: custom title bar with window controls, sidebar and the Start page's on-air bar.</summary>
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
    public void Every_left_press_on_the_drag_area_goes_to_the_host()
    {
        // User 2026-11-04: double click made the window jump. The browser's click count is unreliable once the first
        // press entered Windows' move loop; the host decides drag or maximize from the press times (CaptionClicks).
        var cut = _ctx.RenderWithServices<TitleBar>();
        var drag = cut.Find("#titlebar-drag");

        drag.MouseDown(new MouseEventArgs { Button = 0, Detail = 1 });
        drag.MouseDown(new MouseEventArgs { Button = 0, Detail = 2 });
        Assert.Equal(["Press", "Press"], _ctx.WindowChrome.Calls);

        drag.MouseDown(new MouseEventArgs { Button = 2, Detail = 1 }); // right button: nothing
        Assert.Equal(["Press", "Press"], _ctx.WindowChrome.Calls);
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
    public void The_layout_has_no_animated_scene_behind_the_content()
    {
        var cut = RenderLayout();

        Assert.Empty(cut.FindAll(".scene, .blob"));
        Assert.NotNull(cut.Find(".titlebar"));
        Assert.NotNull(cut.Find(".side"));
        Assert.NotNull(cut.Find(".main"));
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
        var cut = _ctx.RenderWithServices<NavMenu>();

        var links = cut.FindAll("a.nav-link");
        Assert.Equal(["Start", "Na żywo", "Wyniki", "Telemetria", "Ustawienia", "Diagnostyka"], links.Select(a => a.GetAttribute("aria-label")));
        Assert.Equal(["Start", "Na żywo", "Wyniki", "Telemetria", "Ustawienia", "Diagnostyka"], links.Select(a => a.GetAttribute("title")));
    }

    [Fact]
    public void Sidebar_links_every_section_including_settings()
    {
        var cut = _ctx.RenderWithServices<NavMenu>();

        Assert.Empty(cut.FindAll(".nav-link.soon"));
        Assert.Equal(["", "live", "standings", "telemetry", "settings", "diagnostics"], cut.FindAll("a").Select(a => a.GetAttribute("href")));
    }

    [Fact]
    public void Sidebar_status_card_shows_simhub_only()
    {
        var cut = RenderLayout();

        Assert.Contains("Nie działa", cut.Find("#side-simhub").TextContent);
        Assert.Contains("bad", cut.Find("#side-simhub").ClassList);
        Assert.Empty(cut.FindAll("#side-heartbeat"));
        Assert.Empty(cut.FindAll("#side-broker"));
    }

    [Theory]
    [InlineData(true, "on")]
    [InlineData(false, "off")]
    public void Spotter_on_air_bar_follows_the_spotter_switch(bool on, string expected)
    {
        _ctx.InstallVoicePack("pl", PitChief.Core.Radio.PhraseIds.SpotLeft);
        _ctx.SaveSettings(_ctx.SettingsStore.Load() with { OwnSpotter = on });

        var cut = _ctx.RenderWithServices<Start>();

        var bar = cut.Find("#own-spotter-onair");
        Assert.Contains("onair", bar.ClassList);
        Assert.Contains(expected, bar.ClassList);
        Assert.Single(bar.ClassList, c => c is "on" or "off" or "bad");
        Assert.Empty(cut.FindAll(".orb"));
    }

    [Fact]
    public void The_sidebar_ends_with_the_app_version()
    {
        var cut = RenderLayout();

        var version = cut.Find(".side > #app-version");
        Assert.Equal("v" + _ctx.Updates.Current.ToString(3), version.TextContent.Trim());
        Assert.Equal("app-version", cut.Find(".side").LastElementChild!.Id);
    }

    private IRenderedComponent<MainLayout> RenderLayout()
        => _ctx.RenderWithServices<MainLayout>(p => p.Add(l => l.Body, (RenderFragment)(b => b.AddContent(0, "body"))));
}
