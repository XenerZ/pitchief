using System.Runtime.InteropServices;
using PitChief.Core.Input;

namespace PitChief.Host.Input;

/// <summary>
/// <see cref="IKeySender"/> over <c>SendInput</c> with scan codes: a DirectInput key code is the key's scan code (set 1),
/// which is what CrewChief's DirectInput keyboard reports for the bindings PitChief makes (radio test: DIK_F15).
/// </summary>
public sealed class WindowsKeySender : IKeySender
{
    private const uint InputKeyboard = 1;
    private const uint KeyEventScanCode = 0x0008;
    private const uint KeyEventKeyUp = 0x0002;
    private const uint KeyEventExtendedKey = 0x0001;

    public bool Press(int directInputKey)
    {
        // DIK codes above 0x80 are extended keys (0xE0 prefix).
        var extended = directInputKey >= 0x80 ? KeyEventExtendedKey : 0;
        var scan = (ushort)(directInputKey & 0x7F);
        Input[] inputs =
        [
            Key(scan, KeyEventScanCode | extended),
            Key(scan, KeyEventScanCode | extended | KeyEventKeyUp),
        ];
        return SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()) == inputs.Length;
    }

    private static Input Key(ushort scan, uint flags)
        => new() { Type = InputKeyboard, Union = new InputUnion { Keyboard = new KeyboardInput { Scan = scan, Flags = flags } } };

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Union;
    }

    // The union must be as large as its largest member (MOUSEINPUT) for SendInput's size check.
    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int Dx;
        public int Dy;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort Scan;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }
}
