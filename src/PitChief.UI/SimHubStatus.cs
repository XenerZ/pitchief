using System.Globalization;
using PitChief.Core.Race;

namespace PitChief.UI;

/// <summary>SimHub's state in one short line (sidebar, Diagnostics).</summary>
public static class SimHubStatus
{
    public static string Text(Texts t, DiagnosticsReading reading, CultureInfo culture) => reading.SimHub switch
    {
        SimSourceState.Live when reading.SimHubHz is { } hz => t.Format("SimHubLiveHz", hz.ToString("0", culture)),
        SimSourceState.Live => t["SimHubLive"],
        SimSourceState.NoGame => t["SimHubNoGame"],
        SimSourceState.FormatChanged => t["SimHubFormatChanged"],
        _ => t["SimHubUnavailable"],
    };

    /// <summary>CSS state: <c>ok</c> live, <c>bad</c> unavailable or broken, none while waiting for a game.</summary>
    public static string? Class(DiagnosticsReading reading) => reading.SimHub switch
    {
        SimSourceState.Live => "ok",
        SimSourceState.NoGame => null,
        _ => "bad",
    };
}
