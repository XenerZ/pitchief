using System.Reflection;

namespace PitChief.Core.Radio;

/// <summary>Ids of the recorded phrases the spotter and the engineer say (numbers come from the voice pack's grammar).</summary>
public static class PhraseIds
{
    public const string SpotLeft = "spot_left";
    public const string SpotRight = "spot_right";
    public const string SpotThreeWide = "spot_three_wide";
    public const string SpotStillLeft = "spot_still_left";
    public const string SpotStillRight = "spot_still_right";
    public const string SpotClear = "spot_clear";
    public const string SpotClearLeft = "spot_clear_left";
    public const string SpotClearRight = "spot_clear_right";

    public const string EngGreen = "eng_green";
    public const string EngYellow = "eng_yellow";
    public const string EngBlue = "eng_blue";
    public const string EngBlack = "eng_black";
    public const string EngChequered = "eng_chequered";
    public const string EngLastLap = "eng_last_lap";
    public const string EngBestLap = "eng_best_lap";
    public const string EngGapAhead = "eng_gap_ahead";
    public const string EngGapBehind = "eng_gap_behind";
    public const string EngFuel5 = "eng_fuel_5";
    public const string EngFuel2 = "eng_fuel_2";
    public const string EngFuel1 = "eng_fuel_1";

    /// <summary>Every id above.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        .. typeof(PhraseIds).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!),
    ];
}
