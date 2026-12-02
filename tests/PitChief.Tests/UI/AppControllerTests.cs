using PitChief.Core;

namespace PitChief.Tests.UI;

[Collection(UiCollection.Name)]
public sealed class AppControllerTests : IDisposable
{
    private readonly UiTestContext _ctx = new();

    public void Dispose() => _ctx.Dispose();

    [Fact]
    public async Task Startup_applies_saved_language()
    {
        _ctx.SaveSettings(new AppSettings { Language = "en" });

        await _ctx.Controller.StartupAsync(CancellationToken.None);

        Assert.Equal("en", _ctx.State.Culture.Name);
        Assert.Equal("en", System.Globalization.CultureInfo.DefaultThreadCurrentUICulture?.Name);
    }

    [Fact]
    public void Language_switch_is_saved()
    {
        _ctx.Controller.SetLanguage("en");

        Assert.Equal("en", _ctx.SettingsStore.Load().Language);
        Assert.Equal("en", _ctx.State.Culture.Name);
    }
}
