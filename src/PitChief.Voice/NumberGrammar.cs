using System.Globalization;
using PitChief.Core.Radio;

namespace PitChief.Voice;

/// <summary>
/// Which recorded clips say a part of a call. Numbers are never synthesised: every value PitChief says has its own
/// recording (a gap under 10 s as one clip, "jeden przecinek dwa"), and the unit is picked by the language's grammar.
/// </summary>
public static class NumberGrammar
{
    public const double MaxGapSeconds = 60;
    public const int MaxPosition = 56;
    public const int MaxLapMinutes = 9;

    public static IReadOnlyList<string> Clips(RadioPart part, string language)
    {
        ArgumentNullException.ThrowIfNull(part);
        return part switch
        {
            Phrase p => [p.Id],
            Seconds s => SecondsClips(s.Value, language),
            Ordinal o => o.Value is >= 1 and <= MaxPosition ? [$"position/p{I(o.Value)}"] : [],
            LapTime t => LapTimeClips(t.Seconds),
            _ => [],
        };
    }

    private static string[] SecondsClips(double value, string language)
    {
        if (!double.IsFinite(value) || value < 0) return [];
        var tenths = (int)Math.Round(value * 10, MidpointRounding.AwayFromZero);
        if (tenths < 100)
        {
            tenths = Math.Max(tenths, 1);
            return [$"gap_{I(tenths / 10)}_{I(tenths % 10)}", "unit_s_few"];
        }

        var whole = (int)Math.Round(value, MidpointRounding.AwayFromZero);
        return whole > MaxGapSeconds ? [] : [$"num_{I(whole)}", WholeSecondsUnit(whole, language)];
    }

    /// <summary>Polish: 1 sekunda, 2–4 sekundy (not 12–14), else sekund; English: 1 second, else seconds.</summary>
    private static string WholeSecondsUnit(int n, string language)
    {
        if (n == 1) return "unit_s_one";
        if (language != "pl") return "unit_s_few";
        var last = n % 10;
        var lastTwo = n % 100;
        return last is >= 2 and <= 4 && lastTwo is < 12 or > 14 ? "unit_s_few" : "unit_s_many";
    }

    private static string[] LapTimeClips(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds <= 0) return [];
        var tenths = (int)Math.Round(seconds * 10, MidpointRounding.AwayFromZero);
        var minutes = tenths / 600;
        if (minutes > MaxLapMinutes) return [];
        var secs = tenths / 10 % 60;
        var rest = $"lt_s_{secs.ToString("00", CultureInfo.InvariantCulture)}";
        var tenth = $"lt_t_{I(tenths % 10)}";
        return minutes > 0 ? [$"lt_m_{I(minutes)}", rest, tenth] : [rest, tenth];
    }

    private static string I(int n) => n.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Every clip id a voice pack must have: the phrases and every number the grammar can say.</summary>
public static class PhraseCatalog
{
    public static IEnumerable<string> RequiredIds()
    {
        foreach (var id in PhraseIds.All) yield return id;
        for (var t = 1; t < 100; t++) yield return $"gap_{t / 10}_{t % 10}";
        for (var n = 10; n <= NumberGrammar.MaxGapSeconds; n++) yield return $"num_{n}";
        yield return "unit_s_one";
        yield return "unit_s_few";
        yield return "unit_s_many";
        for (var p = 1; p <= NumberGrammar.MaxPosition; p++) yield return $"position/p{p}";
        for (var m = 1; m <= NumberGrammar.MaxLapMinutes; m++) yield return $"lt_m_{m}";
        for (var s = 0; s < 60; s++) yield return $"lt_s_{s:00}";
        for (var t = 0; t < 10; t++) yield return $"lt_t_{t}";
    }
}
