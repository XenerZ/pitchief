using System.Globalization;

namespace PitChief.UI;

/// <summary>Everything the UI shows that outlives a single page: the language.</summary>
/// <remarks>
/// One instance per app (registered as a singleton, shared by the Blazor UI and the WPF host). <see cref="Changed"/> can be
/// raised on any thread; subscribers marshal to their own thread, e.g. with <c>InvokeAsync(StateHasChanged)</c>.
/// </remarks>
public sealed class AppState
{
    public static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl");
    public static readonly CultureInfo English = CultureInfo.GetCultureInfo("en");

    private volatile CultureInfo _culture = Polish;

    public event Action? Changed;

    /// <summary>The UI language (neutral culture "pl" or "en").</summary>
    public CultureInfo Culture => _culture;

    public void SetCulture(CultureInfo culture)
    {
        _culture = culture ?? throw new ArgumentNullException(nameof(culture));
        RaiseChanged();
    }

    private void RaiseChanged()
    {
        var handlers = Changed;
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
