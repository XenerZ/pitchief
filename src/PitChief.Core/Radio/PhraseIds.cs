using System.Reflection;

namespace PitChief.Core.Radio;

/// <summary>
/// Ids of the recorded phrases the spotter and the engineer say: CrewChief's message ids (<c>&lt;category&gt;/&lt;message&gt;</c>,
/// the voice packs follow its catalogue, MIT); numbers come from the voice pack's grammar.
/// </summary>
public static class PhraseIds
{
    public const string SpotLeft = "spotter/car_left";
    public const string SpotRight = "spotter/car_right";
    public const string SpotThreeWide = "spotter/in_the_middle";
    public const string SpotStill = "spotter/still_there";
    public const string SpotClear = "spotter/clear";
    public const string SpotClearLeft = "spotter/clear_left";
    public const string SpotClearRight = "spotter/clear_right";

    public const string EngGreen = "lap_counter/green_green_green";
    public const string EngYellow = "flags/yellow_flag";
    public const string EngBlue = "flags/blue_flag";
    public const string EngBlack = "flags/black_flag";
    public const string EngChequered = "lap_counter/finished_race";
    public const string EngLastLap = "lap_counter/last_lap";
    public const string EngBestLap = "lap_times/personal_best";
    public const string EngGapAhead = "timings/gap_in_front_is_now";
    public const string EngGapBehind = "timings/gap_behind_is_now";
    public const string EngFuel4 = "fuel/four_laps_fuel";
    public const string EngFuel2 = "fuel/two_laps_fuel";
    public const string EngFuel1 = "fuel/one_lap_fuel";

    /// <summary>Every id above.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        .. typeof(PhraseIds).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!),
    ];
}
