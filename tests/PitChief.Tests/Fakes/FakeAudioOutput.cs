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

    /// <summary>The full path of each file played, in order (to tell voices apart).</summary>
    public List<string> PlayedFiles { get; } = [];

    public int Attempts { get; private set; }

    public bool Unavailable { get; set; }

    public List<AudioDevice> DeviceList { get; } = [new("dev-1", "Headset"), new("dev-2", "Speakers")];

    /// <summary>Runs after each file is "played" (e.g. to queue a call mid-message).</summary>
    public Action<string>? AfterPlay { get; set; }

    public (string? Device, double Volume) LastOptions { get; private set; }

    /// <summary>A clip of this id plays until it is cancelled (a long phrase); it then lands in <see cref="Cut"/>.</summary>
    public string? Hold { get; set; }

    /// <summary>Completes when the held clip has started.</summary>
    public TaskCompletionSource Holding { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public List<string> Cut { get; } = [];

    /// <summary>Clips of these ids are broken files.</summary>
    public HashSet<string> Unreadable { get; } = [];

    public IReadOnlyList<AudioDevice> Devices() => DeviceList;

    public async Task PlayAsync(string wavFile, string? deviceId, double volume, CancellationToken ct)
    {
        Attempts++;
        if (Unavailable) throw new AudioUnavailableException("no device");
        var name = PhrasePack.IdOfFile(wavFile);
        if (Unreadable.Contains(name)) throw new ClipUnreadableException(wavFile, "broken file");
        if (name == Hold)
        {
            Holding.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, ct);
            }
            catch (OperationCanceledException)
            {
                lock (_played) Cut.Add(name);
                throw;
            }
        }

        lock (_played)
        {
            _played.Add(name);
            PlayedFiles.Add(wavFile);
        }
        LastOptions = (deviceId, volume);
        AfterPlay?.Invoke(name);
    }
}
