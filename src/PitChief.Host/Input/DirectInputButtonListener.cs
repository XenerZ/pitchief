using System.Windows.Interop;
using Microsoft.Extensions.Logging;
using PitChief.Core.Input;
using Vortice.DirectInput;

namespace PitChief.Host.Input;

/// <summary>
/// "Press a button" for the settings screen: DirectInput on every attached game controller and the keyboard, in the
/// form CrewChief stores in ControllerData (M0/E6: keyboard GUID <c>6f1d2b61-…</c>, type 19, button = DIK key code;
/// controller name "&lt;type&gt;: &lt;product&gt;", e.g. "Driving: SIMAGIC Alpha Series Wheelbase").
/// </summary>
/// <remarks>
/// Devices are opened for one wait only (background, non-exclusive), so CrewChief and the game keep their access.
/// The first poll is the baseline: a button already held when the dialog opens does not count.
/// </remarks>
public sealed class DirectInputButtonListener(ILogger<DirectInputButtonListener> logger) : IButtonListener
{
    private const int KeyboardType = 19;
    private static readonly Guid SysKeyboard = new("6f1d2b61-d5a0-11cf-bfc7-444553540000");
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(10);

    public IReadOnlyList<InputDevice> Devices()
    {
        try
        {
            using var input = DInput.DirectInput8Create();
            return Instances(input).Select(i => new InputDevice(i.InstanceGuid.ToString(), NameOf(i), (int)i.Type)).ToList();
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Could not list DirectInput devices");
            return [];
        }
    }

    public async Task<ButtonPress?> WaitForPressAsync(TimeSpan timeout, CancellationToken ct)
    {
        var hwnd = await WindowHandleAsync();
        IDirectInput8? input = null;
        var devices = new List<Device>();
        try
        {
            input = DInput.DirectInput8Create();
            foreach (var instance in Instances(input))
            {
                try
                {
                    devices.Add(Device.Open(input, instance, hwnd));
                }
                catch (Exception e)
                {
                    logger.LogInformation(e, "DirectInput device {Name} could not be opened", instance.ProductName);
                }
            }

            foreach (var device in devices.ToList())
            {
                if (!device.TryBaseline(out var error))
                {
                    logger.LogInformation(error, "DirectInput device {Name} could not be read", device.Name);
                    device.Dispose();
                    devices.Remove(device);
                }
            }

            var deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(PollInterval, ct);
                foreach (var device in devices)
                {
                    if (device.Poll() is not { } press) continue;

                    // Esc closes the dialog: a new Esc on the keyboard is a cancel, never a binding (it may arrive here
                    // before the dialog's own cancel does).
                    if (press.DeviceType == KeyboardType && press.ButtonIndex == (int)Key.Escape) throw new OperationCanceledException();
                    return press;
                }
            }

            return null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Waiting for a button press failed");
            return null;
        }
        finally
        {
            foreach (var device in devices) device.Dispose();
            input?.Dispose();
        }
    }

    // Every attached device with buttons (wheels, pedals, button boxes reported as Device/ControlDevice/Remote) except
    // pointers, plus the system keyboard (not each physical keyboard).
    private static IEnumerable<DeviceInstance> Instances(IDirectInput8 input)
        => input.GetDevices(DeviceClass.All, DeviceEnumerationFlags.AttachedOnly)
            .Where(i => i.Type is not (DeviceType.Mouse or DeviceType.ScreenPointer)
                        && (i.Type != DeviceType.Keyboard || i.InstanceGuid == SysKeyboard));

    private static string NameOf(DeviceInstance instance)
        => (int)instance.Type == KeyboardType ? "Keyboard" : $"{instance.Type}: {instance.ProductName.Trim()}";

    private static Task<IntPtr> WindowHandleAsync()
    {
        var app = System.Windows.Application.Current;
        return app is null
            ? Task.FromResult(IntPtr.Zero)
            : app.Dispatcher.InvokeAsync(() => app.MainWindow is { } w ? new WindowInteropHelper(w).Handle : IntPtr.Zero).Task;
    }

    /// <summary>One opened device and its previous state.</summary>
    private sealed class Device : IDisposable
    {
        private readonly IDirectInputDevice8 _device;
        private readonly DeviceInstance _instance;
        private readonly bool _keyboard;
        private bool[] _buttons = [];
        private int[] _povs = [];
        private HashSet<Key> _keys = [];

        private Device(IDirectInputDevice8 device, DeviceInstance instance)
        {
            _device = device;
            _instance = instance;
            _keyboard = (int)instance.Type == KeyboardType;
        }

        public static Device Open(IDirectInput8 input, DeviceInstance instance, IntPtr hwnd)
        {
            var device = input.CreateDevice(instance.InstanceGuid);
            try
            {
                // Vortice returns failures as a Result instead of throwing: check each step.
                device.SetCooperativeLevel(hwnd, CooperativeLevel.Background | CooperativeLevel.NonExclusive).CheckError();
                (instance.Type == DeviceType.Keyboard ? device.SetDataFormat<RawKeyboardState>() : device.SetDataFormat<RawJoystickState>()).CheckError();
                device.Acquire().CheckError();
                return new Device(device, instance);
            }
            catch
            {
                device.Dispose();
                throw;
            }
        }

        public string Name => NameOf(_instance);

        /// <summary>Reads the state held when the dialog opened; false (with the error) when the device cannot be read.</summary>
        public bool TryBaseline(out Exception? error)
        {
            error = null;
            try
            {
                if (_keyboard) _keys = [.. _device.GetCurrentKeyboardState().PressedKeys];
                else
                {
                    _device.Poll();
                    var state = _device.GetCurrentJoystickState();
                    _buttons = state.Buttons.ToArray();
                    _povs = state.PointOfViewControllers.ToArray();
                }

                return true;
            }
            catch (Exception e)
            {
                error = e;
                return false;
            }
        }

        public ButtonPress? Poll()
        {
            var guid = _instance.InstanceGuid.ToString();
            var name = NameOf(_instance);
            var type = (int)_instance.Type;

            if (_keyboard)
            {
                Key[] keys;
                try
                {
                    keys = [.. _device.GetCurrentKeyboardState().PressedKeys];
                }
                catch (Exception)
                {
                    // The keyboard became unreadable: the controllers keep working.
                    return null;
                }

                var pressed = keys.FirstOrDefault(k => !_keys.Contains(k));
                _keys = [.. keys];
                return pressed != default ? new ButtonPress(guid, name, type, (int)pressed, false, 0) : null;
            }

            if (Read() is not { } state) return null;
            ButtonPress? result = null;
            for (var i = 0; i < state.Buttons.Length && result is null; i++)
            {
                if (state.Buttons[i] && (i >= _buttons.Length || !_buttons[i])) result = new ButtonPress(guid, name, type, i, false, 0);
            }

            for (var i = 0; i < state.PointOfViewControllers.Length && result is null; i++)
            {
                var pov = state.PointOfViewControllers[i];
                var was = i < _povs.Length ? _povs[i] : -1;
                if (pov >= 0 && pov != was) result = new ButtonPress(guid, name, type, i, true, pov);
            }

            _buttons = state.Buttons.ToArray();
            _povs = state.PointOfViewControllers.ToArray();
            return result;
        }

        public void Dispose()
        {
            try { _device.Unacquire(); } catch (Exception) { /* already gone */ }
            _device.Dispose();
        }

        private JoystickState? Read()
        {
            try
            {
                _device.Poll();
                return _device.GetCurrentJoystickState();
            }
            catch (Exception)
            {
                // Unplugged during the wait: the device just stops reporting.
                return null;
            }
        }
    }
}
