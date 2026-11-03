namespace PitChief.Core.Input;

/// <summary>Presses a keyboard key system-wide, as a DirectInput key code (DIK_*), so CrewChief's DirectInput keyboard sees it.</summary>
public interface IKeySender
{
    /// <summary>
    /// Key down, held for <see cref="HoldTime"/>, then up (CrewChief polls its devices, so an instant tap is missed);
    /// false when Windows refused the input.
    /// </summary>
    Task<bool> PressAsync(int directInputKey, CancellationToken ct);

    /// <summary>Longer than CrewChief's device poll.</summary>
    static readonly TimeSpan HoldTime = TimeSpan.FromMilliseconds(150);
}
