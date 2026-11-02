using PitChief.Core.Input;

namespace PitChief.Tests.Fakes;

/// <summary>Hands out queued presses; with nothing queued it waits until the token is cancelled or the timeout passes.</summary>
public sealed class FakeButtonListener : IButtonListener
{
    public Queue<ButtonPress?> Presses { get; } = new();

    public List<InputDevice> DeviceList { get; } = [new("6f1d2b61-d5a0-11cf-bfc7-444553540000", "Keyboard", 19)];

    public int Waits { get; private set; }

    /// <summary>When true, an empty queue waits for cancellation instead of returning the timeout result at once.</summary>
    public bool Block { get; set; }

    public IReadOnlyList<InputDevice> Devices() => DeviceList;

    public async Task<ButtonPress?> WaitForPressAsync(TimeSpan timeout, CancellationToken ct)
    {
        Waits++;
        if (Presses.Count > 0) return Presses.Dequeue();
        if (!Block) return null;
        await Task.Delay(Timeout.Infinite, ct);
        return null;
    }
}
