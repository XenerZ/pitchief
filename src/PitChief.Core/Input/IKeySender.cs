namespace PitChief.Core.Input;

/// <summary>Presses a keyboard key system-wide, as a DirectInput key code (DIK_*), so CrewChief's DirectInput keyboard sees it.</summary>
public interface IKeySender
{
    /// <summary>Key down and up; false when Windows refused the input.</summary>
    bool Press(int directInputKey);
}
