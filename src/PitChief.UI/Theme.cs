namespace PitChief.UI;

/// <summary>PitChief's colours. <c>wwwroot/app.css</c> defines the same values as CSS variables; the host uses these for native chrome.</summary>
public static class Theme
{
    /// <summary>Dark graphite background.</summary>
    public const string Background = "#1B1E24";

    /// <summary>Accent (primary actions, highlights).</summary>
    public const string Accent = "#FFC83D";

    /// <summary>Running / success.</summary>
    public const string Green = "#3DDC84";

    /// <summary>Transitional states (starting, restarting) and information.</summary>
    public const string Purple = "#B57BFF";

    /// <summary>Errors and hung states.</summary>
    public const string Red = "#FF5A4E";
}
