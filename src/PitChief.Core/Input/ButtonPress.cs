namespace PitChief.Core.Input;

/// <summary>A controller or keyboard button the user pressed, in CrewChief's ControllerData terms.</summary>
/// <param name="DeviceGuid">DirectInput instance GUID (keyboard: <c>6f1d2b61-d5a0-11cf-bfc7-444553540000</c>).</param>
/// <param name="DeviceType">DirectInput device type as an int (keyboard 19).</param>
/// <param name="ButtonIndex">Button number; for the keyboard the DirectInput key code; for a POV the POV index.</param>
/// <param name="UsePov">The press is a point-of-view (hat) direction.</param>
/// <param name="PovValue">POV direction in hundredths of a degree.</param>
public sealed record ButtonPress(string DeviceGuid, string DeviceName, int DeviceType, int ButtonIndex, bool UsePov, int PovValue);
