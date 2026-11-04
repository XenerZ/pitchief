namespace PitChief.Voice;

/// <summary>An audio output device: <paramref name="Id"/> is what <see cref="IAudioOutput.PlayAsync"/> takes.</summary>
public sealed record AudioDevice(string Id, string Name);

/// <summary>The device is gone (headset unplugged) or there is none.</summary>
public sealed class AudioUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Plays WAV files on a chosen device.</summary>
public interface IAudioOutput
{
    IReadOnlyList<AudioDevice> Devices();

    /// <summary>Plays the whole file; <paramref name="deviceId"/> null = the default device; volume 0–1.</summary>
    /// <exception cref="AudioUnavailableException">No such device and no default one.</exception>
    Task PlayAsync(string wavFile, string? deviceId, double volume, CancellationToken ct);
}

/// <summary>Plays nothing (no audio library available).</summary>
public sealed class NullAudioOutput : IAudioOutput
{
    public IReadOnlyList<AudioDevice> Devices() => [];

    public Task PlayAsync(string wavFile, string? deviceId, double volume, CancellationToken ct)
        => throw new AudioUnavailableException("No audio output is available");
}
