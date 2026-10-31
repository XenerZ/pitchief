using PitChief.UI;

namespace PitChief.Tests.Fakes;

/// <summary>Records the window commands the custom title bar sends to the host.</summary>
public sealed class FakeWindowChrome : IWindowChrome
{
    public List<string> Calls { get; } = [];

    public bool IsMaximized { get; private set; }

    public bool IsActive { get; private set; } = true;

    public event Action? StateChanged;

    public event Action? ActiveChanged;

    public void Minimize() => Calls.Add("Minimize");

    public void ToggleMaximize() => Calls.Add("ToggleMaximize");

    public void Close() => Calls.Add("Close");

    public void BeginDrag() => Calls.Add("BeginDrag");

    public void ShowSystemMenu() => Calls.Add("ShowSystemMenu");

    /// <summary>Simulates the host window being maximized or restored (e.g. with Win+Up), on another thread like the host may.</summary>
    public void SetMaximized(bool maximized)
    {
        IsMaximized = maximized;
        StateChanged?.Invoke();
    }

    /// <summary>Simulates the host window gaining or losing activation (or being minimized).</summary>
    public void SetActive(bool active)
    {
        IsActive = active;
        ActiveChanged?.Invoke();
    }
}
