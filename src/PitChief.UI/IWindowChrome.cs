namespace PitChief.UI;

/// <summary>
/// The host window behind PitChief's own (HTML) title bar: the caption buttons and the drag area call these instead of the
/// system title bar, which the host hides.
/// </summary>
/// <remarks>
/// One instance per app, implemented by the WPF host on its UI thread. <see cref="StateChanged"/> may be raised on any
/// thread; subscribers marshal with <c>InvokeAsync</c>.
/// </remarks>
public interface IWindowChrome
{
    /// <summary>The window fills the screen; the title bar shows "restore" instead of "maximize".</summary>
    bool IsMaximized { get; }

    /// <summary>Raised after the window was maximized, restored or minimized (by the buttons, Win+arrows, snapping, ...).</summary>
    event Action? StateChanged;

    void Minimize();

    /// <summary>Maximizes the window, or restores it when it is maximized.</summary>
    void ToggleMaximize();

    /// <summary>Closes the window the same way the system close button would (hide to tray, or exit).</summary>
    void Close();

    /// <summary>Starts moving the window with the mouse; call while the left button is pressed on the drag area.</summary>
    void BeginDrag();
}
