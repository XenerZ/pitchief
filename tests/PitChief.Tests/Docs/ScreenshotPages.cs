using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using PitChief.Bridge.State;
using PitChief.Bridge.Telemetry;
using PitChief.Core.Race;
using PitChief.Core.Radio;
using PitChief.Telemetry.Analysis;
using PitChief.Telemetry.Field;
using PitChief.Telemetry.Laps;
using PitChief.Telemetry.Live;
using PitChief.Telemetry.Storage;
using PitChief.Bridge;
using PitChief.UI;
using PitChief.UI.Layout;
using PitChief.UI.Pages;
using PitChief.Voice;

namespace PitChief.Tests.Docs;

/// <summary>
/// Not a test of behaviour: renders the real pages with demo data into standalone HTML for the README screenshots
/// (tools/screenshots/make.ps1 sets PITCHIEF_SHOTS to the output folder and turns the HTML into PNGs with Edge).
/// Does nothing in a normal test run.
/// </summary>
[Collection(PitChief.Tests.UI.UiCollection.Name)]
public sealed class ScreenshotPages : IDisposable
{
    private static readonly SessionKey Key = new("demo", 1000, "LMU", "Autodromo Enzo e Dino Ferrari", "Porsche 963", "Race");
    private static readonly DateTimeOffset At = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly ReferenceChoice SessionBest = new(ReferenceKind.SessionBest, null);
    private static readonly string[] Names = ["Alex Moreau", "Sam Keller", "Jo Tanaka", "Pat Novak", "Rin Aoki", "Max Lindqvist", "Eli Costa", "Dana Reyes"];

    private readonly PitChief.Tests.UI.UiTestContext _ctx = new();

    public void Dispose() => _ctx.Dispose();

    private static string? OutFolder => Environment.GetEnvironmentVariable("PITCHIEF_SHOTS");

    private static IReadOnlyList<LapPoint> Circle(float radius = 100)
        => [.. Enumerable.Range(0, 500).Select(i =>
        {
            var a = i / 500.0 * 2 * Math.PI;
            var r = radius * (1 + 0.25 * Math.Sin(3 * a));
            return new LapPoint(i * 10, i * 0.17f, 150 + 60 * (float)Math.Sin(2 * a), 1, 0, 4, 0, (float)(r * Math.Cos(a)), (float)(r * Math.Sin(a)));
        })];

    private static DriverState Driver(int p, bool player = false) => new()
    {
        Key = Names[p - 1], Name = Names[p - 1], Position = p, Number = (10 + p).ToString(), Car = "Porsche 963", CarClass = p <= 5 ? "Hypercar" : "LMGT3",
        IsPlayer = player, Lap = 12, GapToLeader = (p - 1) * 2.7, GapToPlayer = player ? null : (p - 3) * 2.7, LastLap = 92.3 + p * 0.41, BestLap = 91.1 + p * 0.37,
        StartPosition = p + (p % 3 - 1), Tyre = p % 2 == 0 ? "Medium" : "Soft",
    };

    private static StandingsRow Row(DriverState d, SectorShade a, SectorShade b, SectorShade c) => new(d,
        new SectorTimes(null, null, null), new SectorTimes(28.2 + d.Position * 0.1, 35.7 + d.Position * 0.2, 28.9 + d.Position * 0.1), SectorTimes.Empty,
        (a, b, c), d.Position > 1 ? 2.7 : null, (d.StartPosition ?? 0) - (d.Position ?? 0), []);

    private void Demo()
    {
        _ctx.State.SetCulture(AppState.English);
        _ctx.SaveSettings(_ctx.SettingsStore.Load() with { Language = "en", VoiceLanguage = "en" });

        var drivers = Enumerable.Range(1, 8).Select(p => Driver(p, player: p == 3)).ToArray();
        var rows = drivers.Select((d, i) => Row(d, i == 0 ? SectorShade.SessionBest : SectorShade.None,
            i == 2 ? SectorShade.PersonalBest : SectorShade.None, i == 5 ? SectorShade.Slower : SectorShade.None)).ToArray();
        _ctx.Field.Current = new StandingsView(Key, rows, SectorTimes.Empty, 91.1);

        var state = new RaceState(Key, new FuelEstimate(41.5, 3.2, 12.9, 33.8, 4), At, InSession: true)
        {
            Player = new PlayerTelemetry
            {
                Position = 3, CurrentLap = 12, CompletedLaps = 11, LastLapTime = 92.84, BestLapTime = 91.47, GapAhead = 2.7, GapBehind = 2.7,
                X = 100, Z = 0,
            },
            Info = new SessionInfo { Game = Key.Game, TrackId = Key.Track, TotalLaps = 24, Flag = RaceFlag.None },
        };
        _ctx.RaceStream.Current = state;
        _ctx.Telemetry.Delta = new LiveDelta(-0.214, 91.25, SessionBest);
        _ctx.Telemetry.ReferenceLap = new ReferenceLapInfo(null, 91.1, true, Circle());
        var lap = new StoredLap(11, 7, 11, 92.84, true, false, 1.0, At);
        static CornerComparison Loss(int n, int apex, double loss, params CornerComment[] c) => new(new Corner(n, apex, apex - 20, apex + 20), loss, null, null, 0, c);
        _ctx.Telemetry.LastSummary = new LapSummary(lap, 11, 92.84, 0.62,
        [
            Loss(4, 120, 0.52, new CornerComment(CornerCommentKind.BrakesEarlier, 12)),
            Loss(9, 300, 0.31, new CornerComment(CornerCommentKind.SlowerAtApex, 5), new CornerComment(CornerCommentKind.LaterOnThrottle, 9)),
            Loss(2, 60, 0.18, new CornerComment(CornerCommentKind.LosesOnExit, 0)),
        ], []);

        // Telemetry page: sessions and laps on the demo track.
        var s = _ctx.TelemetryStore;
        s.Sessions.AddRange([
            new StoredSession(1, "LMU", "Autodromo Enzo e Dino Ferrari", "Porsche 963", "Practice", "Me", At.AddHours(-26), At.AddHours(-25), 14, 92.0),
            new StoredSession(7, "LMU", "Autodromo Enzo e Dino Ferrari", "Porsche 963", "Race", "Me", At.AddMinutes(-40), At, 12, 91.47),
            new StoredSession(3, "LMU", "Monza", "Porsche 963", "Qualifying", "Me", At.AddHours(-50), At.AddHours(-49), 6, 84.2),
        ]);
        s.Laps[10] = new StoredLap(10, 7, 9, 91.47, true, false, 1.0, At);
        s.Laps[11] = lap;
        s.Laps[12] = new StoredLap(12, 7, 10, 93.9, false, false, 1.0, At);
        s.Record = s.Laps[10];
        foreach (var id in new long[] { 10, 11, 12 }) s.Points[id] = Circle();
        s.Track = (4909, [new Corner(1, 60, 40, 80), new Corner(2, 120, 100, 140), new Corner(3, 300, 280, 320), new Corner(4, 450, 430, 470)]);

        // One generated own voice with phrases.
        var sample = Path.Combine(_ctx.Root, "sample.wav");
        Directory.CreateDirectory(_ctx.Root);
        File.WriteAllBytes(sample, PitChief.Tests.TestSupport.VoicePackFolder.SilentWav());
        var voice = _ctx.Voices.Add("Demo voice", sample, consent: true);
        voice = _ctx.Voices.SavePhrases(voice.Id, Chattiness.Sometimes,
        [
            new CustomPhrase("", "Nice and smooth, keep it up.", CustomPhraseKind.FollowUp, [PhraseMoment.PersonalBest], "en", Speed: 1.0, Expression: 0.6),
            new CustomPhrase("", "Watch the tyres in the last sector.", CustomPhraseKind.Aside, [], "en"),
        ]);
        using var pack = new PitChief.Tests.TestSupport.VoicePackFolder([PhraseIds.SpotLeft, .. voice.CustomPhrases.Select(p => p.Id)], language: "en");
        var target = _ctx.Voices.PackFolder(voice.Id, "en");
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(pack.Path)) File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        _ctx.SaveSettings(_ctx.SettingsStore.Load() with { ActiveVoice = voice.Id });
        _ctx.Releases.Json = Fake(_ctx.UpdateDownloads.ContentSha256);
        _ctx.InstallVoicePack("en", PhraseIds.SpotLeft, PhraseIds.SpotRight, PhraseIds.SpotClear, PhraseIds.EngBestLap);
    }

    private static string Fake(string sha) => PitChief.Tests.Fakes.FakeReleaseHandler.Release("v0.2.0", sha);

    private void Page<T>(string name, string route, Action<IRenderedComponent<MainLayout>>? act = null) where T : IComponent
    {
        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo(route);
        var cut = _ctx.Render<MainLayout>(p => p.Add(l => l.Body, (RenderFragment)(b =>
        {
            b.OpenComponent<T>(0);
            b.CloseComponent();
        })));
        act?.Invoke(cut);
        Write(name, cut.Markup);
    }

    private static void Write(string name, string markup)
    {
        var dir = OutFolder!;
        Directory.CreateDirectory(Path.Combine(dir, "css"));
        var src = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "PitChief.UI", "wwwroot"));
        foreach (var css in new[] { "app.css", "glass.css", "lib/uplot/uPlot.min.css" })
            File.Copy(Path.Combine(src, css), Path.Combine(dir, "css", Path.GetFileName(css)), overwrite: true);
        File.WriteAllText(Path.Combine(dir, name + ".html"),
            "<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><link rel=\"stylesheet\" href=\"css/uPlot.min.css\">" +
            "<link rel=\"stylesheet\" href=\"css/glass.css\"><link rel=\"stylesheet\" href=\"css/app.css\"></head><body><div id=\"app\">" + markup + "</div></body></html>");
    }

    [Fact]
    public async Task Render_the_pages_for_the_readme()
    {
        if (OutFolder is null) return;
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        Demo();
        _ctx.SimHub.State = SimSourceState.Live;
        _ctx.SimHub.UpdateHz = 60;
        await _ctx.StartBridgeAsync();
        _ctx.Monitor.Poll();

        Page<Start>("start", "/");
        Page<Live>("live", "/live");
        Page<Standings>("standings", "/standings");
        Page<TelemetryPage>("telemetry", "/telemetry", cut =>
        {
            cut.WaitForElement("[data-session-id='7']").Click();
            cut.WaitForElement("[data-lap-id='11']").Click();
            cut.WaitForElement("#compare-b-lap");
        });
        Page<SettingsPage>("settings-voice", "/settings");
        Page<SettingsPage>("voice-phrases", "/settings", cut =>
        {
            cut.Find(".voice-menu-toggle").Click();
            cut.Find(".voice-phrases").Click();
        });
        await _ctx.Updates.CheckAsync();
        Page<SettingsPage>("settings-pitchief", "/settings", cut =>
        {
            cut.Find("button[data-group='pitchief']").Click();
        });
        await Task.CompletedTask;
    }
}
