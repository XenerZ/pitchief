using PitChief.Core.Input;

namespace PitChief.Settings.Controllers;

/// <summary>
/// The Start page's radio test: PitChief presses the keyboard key of CrewChief's "replay the last message" button
/// (right after CrewChief starts, its last message is its own "radio check"). CrewChief's voice-command RADIO_CHECK
/// cannot be bound to a button (availableAction=false), so this button action stands in for it.
/// </summary>
public static class RadioTestBinding
{
    public const string Action = "press_to_replay_the_last_message";
    public const string KeyboardGuid = "6f1d2b61-d5a0-11cf-bfc7-444553540000";

    /// <summary>DIK_F15: a key no keyboard has, so it never clashes with the game.</summary>
    public const int DefaultKey = 0x66;

    /// <summary>Binds the action to F15 when it is unbound and F15 is free; any existing binding is kept.</summary>
    public static ControllerDataFile EnsureBound(ControllerDataFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (file.Assignments.FirstOrDefault(a => a.Action == Action) is { IsAssigned: true }) return file;

        var f15 = new ButtonPress(KeyboardGuid, "Keyboard", 19, DefaultKey, false, 0);
        return ControllerBindings.ConflictFor(file, f15, Action) is null
            ? ControllerBindings.Assign(file, Action, f15, moveFromConflict: false)
            : file;
    }

    /// <summary>The DirectInput key code the action is bound to on the keyboard; null when unbound or on another device.</summary>
    public static int? KeyboardKey(ControllerDataFile file)
        => file.Assignments.FirstOrDefault(a => a.Action == Action) is { IsAssigned: true, UsePov: false } a
           && string.Equals(a.DeviceGuid, KeyboardGuid, StringComparison.OrdinalIgnoreCase)
            ? a.ButtonIndex
            : null;
}
