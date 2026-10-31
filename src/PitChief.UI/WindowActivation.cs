namespace PitChief.UI;

/// <summary>
/// Tells the UI that the user came back to PitChief's main window: the WPF host calls <see cref="RaiseActivated"/> when
/// the window is activated, and pages refresh what may have changed outside PitChief meanwhile (e.g. the profile list).
/// </summary>
/// <remarks>One instance per app. <see cref="Activated"/> is raised on the host's UI thread; subscribers marshal with <c>InvokeAsync</c>.</remarks>
public sealed class WindowActivation
{
    public event Action? Activated;

    public void RaiseActivated()
    {
        var handlers = Activated;
        if (handlers is null) return;

        foreach (var handler in handlers.GetInvocationList().Cast<Action>())
        {
            try
            {
                handler();
            }
            catch (Exception)
            {
                // One broken subscriber (e.g. a component being disposed) must not starve the others.
            }
        }
    }
}
