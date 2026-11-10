namespace PitChief.Voice;

/// <summary>An audio output device: <paramref name="Id"/> is what <see cref="IAudioOutput.PlayAsync"/> takes.</summary>
public sealed record AudioDevice(string Id, string Name);

/// <summary>The device is gone (headset unplugged) or there is none.</summary>
public sealed class AudioUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>One clip cannot be played (missing, truncated or in a format the device refuses); the device itself is fine.</summary>
public sealed class ClipUnreadableException(string file, string message, Exception? inner = null) : Exception(message, inner)
{
    public string File { get; } = file;
}

/// <summary>Plays WAV files on a chosen device.</summary>
public interface IAudioOutput
{
    IReadOnlyList<AudioDevice> Devices();

    /// <summary>Plays the whole file; <paramref name="deviceId"/> null = the default device; volume 0–1.</summary>
    /// <exception cref="AudioUnavailableException">No such device and no default one, or playback never finished.</exception>
    /// <exception cref="ClipUnreadableException">The file cannot be played.</exception>
    Task PlayAsync(string wavFile, string? deviceId, double volume, CancellationToken ct);
}

/// <summary>Plays nothing (no audio library available).</summary>
public sealed class NullAudioOutput : IAudioOutput
{
    public IReadOnlyList<AudioDevice> Devices() => [];

    public Task PlayAsync(string wavFile, string? deviceId, double volume, CancellationToken ct)
        => throw new AudioUnavailableException("No audio output is available");
}
