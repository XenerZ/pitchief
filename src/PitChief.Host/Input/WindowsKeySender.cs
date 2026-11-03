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

    public async Task<bool> PressAsync(int directInputKey, CancellationToken ct)
    {
        // DIK codes above 0x80 are extended keys (0xE0 prefix).
        var extended = directInputKey >= 0x80 ? KeyEventExtendedKey : 0;
        var scan = (ushort)(directInputKey & 0x7F);
        if (!Send(Key(scan, KeyEventScanCode | extended))) return false;

        // Held across CrewChief's poll; the key is released even when cancelled.
        try
        {
            await Task.Delay(IKeySender.HoldTime, ct).ConfigureAwait(false);
        }
        finally
        {
            Send(Key(scan, KeyEventScanCode | extended | KeyEventKeyUp));
        }

        return true;
    }

    private static bool Send(Input input) => SendInput(1, [input], Marshal.SizeOf<Input>()) == 1;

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
