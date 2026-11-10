using System.Globalization;

namespace PitChief.Voice;

/// <summary>
/// What each number clip of <see cref="NumberGrammar"/> says, per language: gaps under 10 s ("jeden przecinek dwa"),
/// whole seconds (feminine in Polish, they go with "sekundy"), units, lap-time pieces, and in Polish the positions
/// ("pozycja trzecia"; the English ones are CrewChief's own <c>position/p&lt;n&gt;</c>).
/// </summary>
public static class NumberTexts
{
    private static readonly string[] PlDigit = ["zero", "jeden", "dwa", "trzy", "cztery", "pięć", "sześć", "siedem", "osiem", "dziewięć"];
    private static readonly string[] PlTeens = ["dziesięć", "jedenaście", "dwanaście", "trzynaście", "czternaście", "piętnaście", "szesnaście", "siedemnaście", "osiemnaście", "dziewiętnaście"];
    private static readonly string[] PlTens = ["", "", "dwadzieścia", "trzydzieści", "czterdzieści", "pięćdziesiąt", "sześćdziesiąt"];
    private static readonly string[] PlOrdUnits = ["", "pierwsza", "druga", "trzecia", "czwarta", "piąta", "szósta", "siódma", "ósma", "dziewiąta"];
    private static readonly string[] PlOrdTeens = ["dziesiąta", "jedenasta", "dwunasta", "trzynasta", "czternasta", "piętnasta", "szesnasta", "siedemnasta", "osiemnasta", "dziewiętnasta"];
    private static readonly string[] PlOrdTens = ["", "", "dwudziesta", "trzydziesta", "czterdziesta", "pięćdziesiąta"];
    private static readonly string[] EnDigit = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine"];
    private static readonly string[] EnTeens = ["ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"];
    private static readonly string[] EnTens = ["", "", "twenty", "thirty", "forty", "fifty", "sixty"];

    public static IReadOnlyList<(string Id, string Text)> For(string language)
    {
        var pl = language == "pl";
        var list = new List<(string, string)>();
        for (var t = 1; t < 100; t++)
        {
            var (d, f) = (t / 10, t % 10);
            list.Add(($"gap_{d}_{f}", pl ? $"{PlDigit[d]} przecinek {PlDigit[f]}" : $"{EnDigit[d]} point {EnDigit[f]}"));
        }

        for (var n = 10; n <= NumberGrammar.MaxGapSeconds; n++) list.Add(($"num_{n}", pl ? PlNumber(n, feminine: true) : EnNumber(n)));
        list.Add(("unit_s_one", pl ? "sekunda" : "second"));
        list.Add(("unit_s_few", pl ? "sekundy" : "seconds"));
        list.Add(("unit_s_many", pl ? "sekund" : "seconds"));
        if (pl)
        {
            for (var p = 1; p <= NumberGrammar.MaxPosition; p++) list.Add(($"position/p{I(p)}", "pozycja " + PlOrdinal(p)));
        }

        for (var m = 1; m <= NumberGrammar.MaxLapMinutes; m++) list.Add(($"lt_m_{m}", pl ? PlDigit[m] : EnDigit[m]));
        for (var s = 0; s < 60; s++)
        {
            var id = $"lt_s_{s.ToString("00", CultureInfo.InvariantCulture)}";
            if (s < 10) list.Add((id, pl ? $"zero {PlDigit[s]}" : s == 0 ? "oh-oh" : $"oh {EnDigit[s]}"));
            else list.Add((id, pl ? PlNumber(s, feminine: false) : EnNumber(s)));
        }

        for (var t = 0; t < 10; t++) list.Add(($"lt_t_{t}", pl ? $"i {PlDigit[t]}" : $"point {EnDigit[t]}"));
        return list;
    }

    private static string PlNumber(int n, bool feminine)
    {
        string Unit(int u) => feminine && u == 2 ? "dwie" : PlDigit[u];
        if (n < 10) return Unit(n);
        if (n < 20) return PlTeens[n - 10];
        var (t, u) = (n / 10, n % 10);
        return u == 0 ? PlTens[t] : PlTens[t] + " " + Unit(u);
    }

    private static string PlOrdinal(int n)
    {
        if (n < 10) return PlOrdUnits[n];
        if (n < 20) return PlOrdTeens[n - 10];
        var (t, u) = (n / 10, n % 10);
        return u == 0 ? PlOrdTens[t] : PlOrdTens[t] + " " + PlOrdUnits[u];
    }

    private static string EnNumber(int n)
    {
        if (n < 10) return EnDigit[n];
        if (n < 20) return EnTeens[n - 10];
        var (t, u) = (n / 10, n % 10);
        return u == 0 ? EnTens[t] : EnTens[t] + "-" + EnDigit[u];
    }

    private static string I(int n) => n.ToString(CultureInfo.InvariantCulture);
}
