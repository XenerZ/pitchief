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
        Assert.False(Regex.IsMatch(css, @"linear-gradient|radial-gradient"), name + ": gradient");
        Assert.False(Regex.IsMatch(css, @"box-shadow:[^;]*\b0\s+0\s+\d+px"), name + ": glow");
        Assert.False(css.Contains("999px") || css.Contains("--r-pill"), name + ": pill radius");
        Assert.False(css.Contains("text-transform: uppercase"), name + ": uppercase");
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
    public void The_shell_stylesheet_is_flat()
    {
        var css = Read("glass.css");
        var legacy = css.IndexOf("/* Legacy names", StringComparison.Ordinal);
        AssertFlat("glass.css", legacy < 0 ? css : css.Remove(legacy, css.IndexOf("color-scheme", legacy, StringComparison.Ordinal) - legacy));
    }
}
