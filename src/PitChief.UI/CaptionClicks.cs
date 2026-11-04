namespace PitChief.UI;

/// <summary>
/// The title bar's double click, decided like Windows does for a caption: a second press within the double-click time
/// and inside the double-click rectangle around the first. The browser's click count cannot be trusted once the first
/// press handed the mouse to Windows' move loop (it never sees that button go up), so the host decides from here.
/// After a double click the next press starts over.
/// </summary>
public sealed class CaptionClicks(int doubleClickMs, int width, int height)
{
    private long? _lastMs;
    private int _lastX;
    private int _lastY;

    /// <summary>A left press at <paramref name="timeMs"/> (milliseconds, any monotonic clock) and screen position; true = double click.</summary>
    public bool Press(long timeMs, int x, int y)
    {
        var isDouble = _lastMs is { } last && timeMs - last <= doubleClickMs
            && Math.Abs(x - _lastX) <= width / 2 && Math.Abs(y - _lastY) <= height / 2;
        _lastMs = isDouble ? null : timeMs;
        (_lastX, _lastY) = (x, y);
        return isDouble;
    }
}
