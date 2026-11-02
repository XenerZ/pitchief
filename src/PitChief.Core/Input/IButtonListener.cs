namespace PitChief.Core.Input;

/// <summary>An input device as CrewChief's ControllerData lists it.</summary>
public sealed record InputDevice(string Guid, string Name, int DeviceType);

/// <summary>Waits for the user to press a button on any controller or the keyboard (the "press a button" dialog).</summary>
public interface IButtonListener
{
    /// <summary>Devices that can be listened to now (the keyboard included when available).</summary>
    IReadOnlyList<InputDevice> Devices();

    /// <summary>The first button pressed after the call, or null when <paramref name="timeout"/> passes first.</summary>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled (Esc / Cancel).</exception>
    Task<ButtonPress?> WaitForPressAsync(TimeSpan timeout, CancellationToken ct);
}
