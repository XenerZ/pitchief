using NAudio.Wave;

namespace PitChief.Voice;

/// <summary>Plays WAV files with the Windows wave-out API (NAudio). Devices are chosen by name; an unknown name plays on the default one.</summary>
public sealed class NAudioOutput : IAudioOutput
{
    /// <summary>How much longer than the clip playback may take before the device counts as gone (a driver that never returns its buffers).</summary>
    public static readonly TimeSpan PlaybackMargin = TimeSpan.FromSeconds(2);

    public IReadOnlyList<AudioDevice> Devices()
        => [.. Names().Select(name => new AudioDevice(name, name))];

    public static TimeSpan PlaybackLimit(TimeSpan clip) => clip + PlaybackMargin;

    public async Task PlayAsync(string wavFile, string? deviceId, double volume, CancellationToken ct)
    {
        // The file first: a broken clip is the clip's problem, not the device's.
        WaveFileReader reader;
        try
        {
            reader = new WaveFileReader(wavFile);
        }
        catch (Exception e) when (e is IOException or FormatException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            throw new ClipUnreadableException(wavFile, e.Message, e);
        }

        using (reader)
        {
            var device = DeviceNumber(deviceId, Names());
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var output = new WaveOutEvent { DeviceNumber = device };
            output.PlaybackStopped += (_, e) =>
            {
                if (e.Exception is { } error) done.TrySetException(new AudioUnavailableException(error.Message, error));
                else done.TrySetResult();
            };

            try
            {
                output.Init(reader);
                output.Volume = (float)Math.Clamp(volume, 0, 1);
                output.Play();
            }
            catch (NAudio.MmException e) when (e.Result == NAudio.MmResult.WaveBadFormat)
            {
                throw new ClipUnreadableException(wavFile, e.Message, e);
            }
            catch (NAudio.MmException e)
            {
                throw new AudioUnavailableException(e.Message, e);
            }

            await using (ct.Register(() => output.Stop()))
            {
                var limit = Task.Delay(PlaybackLimit(reader.TotalTime), CancellationToken.None);
                if (await Task.WhenAny(done.Task, limit).ConfigureAwait(false) == limit)
                {
                    output.Stop();
                    throw new AudioUnavailableException("Playback did not finish");
                }

                await done.Task.ConfigureAwait(false);
            }

            ct.ThrowIfCancellationRequested();
        }
    }

    /// <summary>The wave-out device number for <paramref name="name"/>; −1 (the default) when absent or null.</summary>
    /// <exception cref="AudioUnavailableException">There is no output device at all.</exception>
    public static int DeviceNumber(string? name, IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (names.Count == 0) throw new AudioUnavailableException("No audio output device");
        if (name is null) return -1;
        for (var i = 0; i < names.Count; i++)
        {
            if (names[i] == name) return i;
        }

        return -1;
    }

    private static List<string> Names()
    {
        var names = new List<string>();
        var count = WaveInterop.waveOutGetNumDevs();
        for (var i = 0; i < count; i++)
        {
            var caps = new WaveOutCapabilities();
            if (WaveInterop.waveOutGetDevCaps((IntPtr)i, out caps, System.Runtime.InteropServices.Marshal.SizeOf(caps)) == NAudio.MmResult.NoError)
                names.Add(caps.ProductName);
        }

        return names;
    }
}
