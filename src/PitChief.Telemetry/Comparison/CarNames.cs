using System.Text;

namespace PitChief.Telemetry.Comparison;

/// <summary>
/// Car names compared across sources: AC gives the player's car as a display name ("Mazda MX5 Cup") and rivals' as an
/// id (<c>ks_mazda_mx5_cup</c>); LMU gives livery names on both sides.
/// </summary>
public static class CarNames
{
    /// <summary>Lower case, without the Kunos <c>ks_</c> prefix, <c>_</c> as spaces, single spaces, trimmed.</summary>
    public static string Normalize(string? car)
    {
        if (string.IsNullOrWhiteSpace(car)) return "";
        var s = car.Trim().ToLowerInvariant().Replace('_', ' ');
        if (s.StartsWith("ks ", StringComparison.Ordinal)) s = s[3..];
        var b = new StringBuilder(s.Length);
        foreach (var ch in s)
            if (ch != ' ' || (b.Length > 0 && b[^1] != ' ')) b.Append(ch);
        return b.ToString().Trim();
    }

    public static bool Same(string? a, string? b) => Normalize(a) is { Length: > 0 } x && x == Normalize(b);
}
