using PitChief.Voice;

namespace PitChief.Tests.Fakes;

/// <summary>Records the files it is asked to play (no sound); can fail like a lost device.</summary>
public sealed class FakeAudioOutput : IAudioOutput
{
    private readonly List<string> _played = [];

    /// <summary>The phrase id of each file played (variants of one id look the same), in order.</summary>
    public IReadOnlyList<string> Played
    {
        get { lock (_played) return [.. _played]; }
    }

    public int Attempts { get; private set; }

    public bool Unavailable { get; set; }

    public List<AudioDevice> DeviceList { get; } = [new("dev-1", "Headset"), new("dev-2", "Speakers")];

    /// <summary>Runs after each file is "played" (e.g. to queue a call mid-message).</summary>
    public Action<string>? AfterPlay { get; set; }

    public (string? Device, double Volume) LastOptions { get; private set; }

    public IReadOnlyList<AudioDevice> Devices() => DeviceList;

    public Task PlayAsync(string wavFile, string? deviceId, double volume, CancellationToken ct)
    {
        Attempts++;
        if (Unavailable) throw new AudioUnavailableException("no device");
        var name = PhrasePack.IdOfFile(wavFile);
        lock (_played) _played.Add(name);
        LastOptions = (deviceId, volume);
        AfterPlay?.Invoke(name);
        return Task.CompletedTask;
    }
}
