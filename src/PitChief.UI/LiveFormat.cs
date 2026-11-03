using System.Globalization;

namespace PitChief.UI;

/// <summary>Number and time formats of the live view.</summary>
public static class LiveFormat
{
    /// <summary>The typographic minus sign (U+2212) used for negative deltas.</summary>
    public const string Minus = "−";

    public const string Dash = "—";

    /// <summary>Laps of fuel kept in the tank when planning the stop; matches <c>FuelStrategy</c>'s default reserve.</summary>
    public const double PitReserveLaps = 0.5;

    /// <summary>
    /// A signed number with three decimals in <paramref name="culture"/> ("−0,214", "+0,120"); "±0,000" when it rounds
    /// to zero.
    /// </summary>
    public static string Signed(double value, CultureInfo culture)
    {
        var rounded = Math.Round(value, 3, MidpointRounding.AwayFromZero);
        var sign = rounded < 0 ? Minus : rounded > 0 ? "+" : "±";
        return sign + Math.Abs(rounded).ToString("0.000", culture);
    }

    /// <summary>A lap time as m:ss.fff ("1:23.456"); the dot is the racing convention in every language.</summary>
    public static string LapTime(double seconds)
    {
        var ms = (long)Math.Round(seconds * 1000, MidpointRounding.AwayFromZero);
        if (ms < 0) ms = 0;
        var minutes = ms / 60_000;
        var rest = ms % 60_000;
        return string.Create(CultureInfo.InvariantCulture, $"{minutes}:{rest / 1000:00}.{rest % 1000:000}");
    }

    /// <summary>A duration as h:mm:ss, or m:ss below an hour (session time left).</summary>
    public static string Clock(double seconds)
    {
        var total = (long)Math.Max(0, Math.Floor(seconds));
        var h = total / 3600;
        var m = total / 60 % 60;
        var s = total % 60;
        return h > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{h}:{m:00}:{s:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{m}:{s:00}");
    }

    /// <summary>
    /// The last lap to pit on (spec §5): <c>currentLap + ⌊(fuelLeft − reserve × average) / average⌋</c>, never before the
    /// current lap; null without a positive average consumption.
    /// </summary>
    public static int? PitWindowLap(int currentLap, double fuelLeft, double averagePerLap, double reserveLaps = PitReserveLaps)
    {
        if (!(averagePerLap > 0) || !double.IsFinite(fuelLeft)) return null;
        var laps = Math.Floor((fuelLeft - reserveLaps * averagePerLap) / averagePerLap);
        return currentLap + (int)Math.Max(0, laps);
    }

    /// <summary>The flag as a CSS suffix (<c>flag-…</c>); null for no flag.</summary>
    public static string? FlagName(PitChief.Core.Race.RaceFlag flag) => flag switch
    {
        PitChief.Core.Race.RaceFlag.Green => "green",
        PitChief.Core.Race.RaceFlag.Yellow => "yellow",
        PitChief.Core.Race.RaceFlag.Blue => "blue",
        PitChief.Core.Race.RaceFlag.White => "white",
        PitChief.Core.Race.RaceFlag.Black => "black",
        PitChief.Core.Race.RaceFlag.Orange => "orange",
        PitChief.Core.Race.RaceFlag.Chequered => "chequered",
        _ => null,
    };
}
