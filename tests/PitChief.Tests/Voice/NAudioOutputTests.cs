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
    public async Task A_broken_or_missing_file_is_unreadable_not_a_lost_device()
    {
        // The file is read before any device is opened: nothing is played.
        var broken = Path.GetTempFileName();
        try
        {
            File.WriteAllText(broken, "not a wav file at all");
            var output = new NAudioOutput();

            var bad = await Assert.ThrowsAsync<ClipUnreadableException>(() => output.PlayAsync(broken, null, 0, CancellationToken.None));
            await Assert.ThrowsAsync<ClipUnreadableException>(() => output.PlayAsync(broken + ".missing", null, 0, CancellationToken.None));
            Assert.Equal(broken, bad.File);
        }
        finally
        {
            File.Delete(broken);
        }
    }

    [Fact]
    public void Playback_waits_at_most_the_clip_plus_a_margin()
    {
        Assert.Equal(TimeSpan.FromSeconds(3.5), NAudioOutput.PlaybackLimit(TimeSpan.FromSeconds(1.5)));
    }

    [Fact]
    public void No_devices_at_all_is_unavailable()
    {
        Assert.Throws<AudioUnavailableException>(() => NAudioOutput.DeviceNumber(null, []));
    }
}
