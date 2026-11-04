using PitChief.Voice;

namespace PitChief.Tests.Voice;

/// <summary>Only the device choice (playing real sound is checked in the app, not in tests).</summary>
public sealed class NAudioOutputTests
{
    private static readonly string[] Names = ["Speakers (Realtek)", "Headset (Arctis 7)"];

    [Fact]
    public void A_named_device_is_found_by_its_name()
    {
        Assert.Equal(1, NAudioOutput.DeviceNumber("Headset (Arctis 7)", Names));
    }

    [Fact]
    public void An_unknown_or_no_name_gives_the_default_device()
    {
        Assert.Equal(-1, NAudioOutput.DeviceNumber(null, Names));
        Assert.Equal(-1, NAudioOutput.DeviceNumber("Unplugged USB", Names));
    }

    [Fact]
    public void No_devices_at_all_is_unavailable()
    {
        Assert.Throws<AudioUnavailableException>(() => NAudioOutput.DeviceNumber(null, []));
    }
}
