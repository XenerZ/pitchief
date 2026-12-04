namespace PitChief.UI;

/// <summary>PitChief's colours. <c>wwwroot/app.css</c> defines the same values as CSS variables; the host uses these for native chrome.</summary>
public static class Theme
{
    /// <summary>Page graphite; also the native window and WebView2 background (no white flash).</summary>
    public const string Background = "#141415";

    /// <summary>Accent (primary actions, highlights).</summary>
    public const string Accent = "#FFB21E";

    /// <summary>Running / success.</summary>
    public const string Green = "#4cc38a";

    /// <summary>Transitional states (starting, restarting) and information.</summary>
    public const string Purple = "#B57BFF";

    /// <summary>Errors and hung states.</summary>
    public const string Red = "#e5484d";
}
