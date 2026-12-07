using System.Text.RegularExpressions;

namespace PitChief.Tests.UI;

/// <summary>Guards for the graphite restyle: the stylesheets must stay flat (no blur, glow, hue gradient, pill or shouting labels).</summary>
public sealed class StyleGuardTests
{
    private static string Read(string file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PitChief.sln"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine(dir!.FullName, "src", "PitChief.UI", "wwwroot", file));
    }

    /// <summary>The text of app.css from one section comment up to the next one given.</summary>
    private static string Section(string from, string to)
    {
        var css = Read("app.css");
        var start = css.IndexOf(from, StringComparison.Ordinal);
        var end = css.IndexOf(to, start + 1, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, $"sections {from} .. {to}");
        return css[start..end];
    }

    private static void AssertFlat(string name, string css)
    {
        Assert.False(css.Contains("backdrop-filter") || Regex.IsMatch(css, @"filter:\s*blur"), name + ": blur");
        Assert.False(Regex.IsMatch(css, @"(?<!repeating-)(linear|radial)-gradient"), name + ": gradient");
        Assert.False(Regex.IsMatch(css, @"box-shadow:\s*0\s+0\s+[1-9]\d*px"), name + ": glow");
        Assert.False(css.Contains("999px") || css.Contains("--r-pill"), name + ": pill radius");
        Assert.False(css.Contains("text-transform: uppercase") || Regex.IsMatch(css, @"letter-spacing:\s*0?\.[1-9]"), name + ": shouting labels");
        Assert.False(Regex.IsMatch(css, @"font-weight:\s*(6|7|8|9)\d\d"), name + ": heavy weight");
    }

    [Fact]
    public void Buttons_fields_cards_notices_and_logs_are_flat()
    {
        AssertFlat("controls and cards", Section("/* ---------- Text", "/* ---------- Start: hero"));
        AssertFlat("notices and logs", Section("/* ---------- Notices and banners", "/* ---------- Radio"));
    }

    [Fact]
    public void The_start_hero_is_flat_and_has_no_orb()
    {
        var hero = Section("/* ---------- Start: hero", "/* ---------- Notices and banners");
        AssertFlat("start hero", hero);
        Assert.DoesNotContain(".orb", hero);
        Assert.DoesNotContain("@keyframes pulse", Read("app.css"));
    }

    [Fact]
    public void The_whole_app_stylesheet_is_flat()
    {
        AssertFlat("app.css", Read("app.css"));
    }

    [Fact]
    public void Timing_figures_use_the_mono_font_with_tabular_digits()
    {
        var css = Read("app.css");
        foreach (var selector in new[] { ".stat-value", ".delta-value", ".delta-predicted", ".diff", ".last-head b" })
        {
            var start = css.IndexOf(selector + " {", StringComparison.Ordinal);
            Assert.True(start >= 0, selector);
            var rule = css[start..css.IndexOf('}', start)];
            Assert.Contains("font-family: var(--mono)", rule);
            Assert.Contains("tabular-nums", rule);
        }
    }

    [Fact]
    public void The_shell_stylesheet_is_flat()
    {
        AssertFlat("glass.css", Read("glass.css"));
    }

    private static double Luminance(string hex)
    {
        static double Channel(int v) { var c = v / 255.0; return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
        return 0.2126 * Channel(Convert.ToInt32(hex[1..3], 16)) + 0.7152 * Channel(Convert.ToInt32(hex[3..5], 16)) + 0.0722 * Channel(Convert.ToInt32(hex[5..7], 16));
    }

    private static string Token(string name) => Regex.Match(Read("glass.css"), @"--" + name + @":\s*(#[0-9A-Fa-f]{6})").Groups[1].Value;

    [Theory]
    [InlineData("ink-3", "surface-1")]
    [InlineData("ink-3", "surface-2")]
    [InlineData("ink-3", "surface-0")]
    [InlineData("ink-2", "surface-2")]
    [InlineData("on-accent", "accent")]
    public void Text_has_at_least_4_5_to_1_contrast(string text, string surface)
    {
        var (a, b) = (Luminance(Token(text)), Luminance(Token(surface)));
        var ratio = (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
        Assert.True(ratio >= 4.5, $"{text} on {surface}: {ratio:F2}:1");
    }

    [Fact]
    public void Buttons_in_scrolling_lists_keep_their_height()
    {
        // A flex-column list with a max-height squeezed its buttons below their content once buttons got a min-height
        // (Telemetry sessions overflowed their rows, 2026-12-04); a button must never shrink.
        var css = Read("app.css");
        var start = css.IndexOf("button {", StringComparison.Ordinal);
        Assert.True(start >= 0);
        Assert.Contains("flex-shrink: 0", css[start..css.IndexOf('}', start)]);
    }

    [Fact]
    public void Lap_rows_wrap_their_flags_instead_of_overflowing_the_card()
    {
        // Telemetry, 2026-12-04: three flags (invalid, pit, partial) pushed a lap row past the narrow card and the list
        // got a horizontal scrollbar.
        var css = Read("app.css");
        string Rule(string selector) { var a = css.IndexOf(selector + " {", StringComparison.Ordinal); Assert.True(a >= 0, selector); return css[a..css.IndexOf('}', a)]; }

        Assert.Contains("flex-wrap: wrap", Rule(".lap-row"));
        Assert.Contains("flex-wrap: wrap", Rule(".lap-flags"));
        Assert.Contains("overflow-x: hidden", Rule(".session-list, .lap-list"));
    }

    [Fact]
    public void The_host_page_shows_a_splash_inside_the_app_root_and_the_window_fades_in()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PitChief.sln"))) dir = dir.Parent;
        var html = File.ReadAllText(Path.Combine(dir!.FullName, "src", "PitChief.Host", "wwwroot", "index.html"));

        Assert.Matches(@"<div id=""app"">\s*<div class=""splash""", html);
        Assert.Contains("prefers-reduced-motion", html);
        Assert.DoesNotContain("gradient", html.Split("<style>")[1].Split("</style>")[0]);
        Assert.Contains("animation: window-in", Read("glass.css"));
    }
}
