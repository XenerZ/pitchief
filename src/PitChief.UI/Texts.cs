using System.Globalization;
using System.Resources;

namespace PitChief.UI;

/// <summary>UI texts from <c>Resources/Strings*.resx</c> in the language currently chosen in <see cref="AppState"/>.</summary>
/// <remarks>
/// The culture is passed explicitly instead of relying on the thread's UI culture, so a language switch takes effect on
/// the next render no matter which thread or execution context renders.
/// </remarks>
public sealed class Texts(AppState state)
{
    private static readonly ResourceManager Resources = new("PitChief.UI.Resources.Strings", typeof(Texts).Assembly);

    public string this[string key] => Get(key, state.Culture);

    public string Format(string key, params object?[] args)
        => string.Format(state.Culture, this[key], args);

    /// <summary>The text for <paramref name="key"/> in <paramref name="culture"/>; the key itself when it is missing.</summary>
    public static string Get(string key, CultureInfo culture) => Resources.GetString(key, culture) ?? key;
}
