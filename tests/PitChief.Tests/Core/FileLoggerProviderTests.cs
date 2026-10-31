using Microsoft.Extensions.Logging;
using PitChief.Core.Logging;
using PitChief.Tests.Fakes;

namespace PitChief.Tests.Core;

public sealed class FileLoggerProviderTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "PitChiefTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void Writes_daily_file_and_keeps_14_most_recent()
    {
        Directory.CreateDirectory(_folder);
        // 20 older daily logs: 2026-01-01 .. 2026-01-20, plus an unrelated file that must survive.
        for (var day = 1; day <= 20; day++)
            File.WriteAllText(Path.Combine(_folder, $"pitchief-202601{day:00}.log"), "old");
        File.WriteAllText(Path.Combine(_folder, "msi-4.19.5.8.log"), "msi");

        var clock = new FakeClock(new DateTimeOffset(2026, 1, 21, 12, 0, 0, TimeSpan.Zero));
        using (var provider = new FileLoggerProvider(_folder, clock))
        {
            var logger = provider.CreateLogger("PitChief.Test");
            logger.LogInformation("Started with {Game}", "LMU");
            logger.LogError(new InvalidOperationException("boom"), "Something failed");

            clock.Advance(TimeSpan.FromDays(1));
            logger.LogWarning("Next day");
        }

        var today = File.ReadAllText(Path.Combine(_folder, "pitchief-20260121.log"));
        Assert.Contains("PitChief.Test", today);
        Assert.Contains("Started with LMU", today);
        Assert.Contains("Something failed", today);
        Assert.Contains("System.InvalidOperationException: boom", today);

        var nextDay = File.ReadAllText(Path.Combine(_folder, "pitchief-20260122.log"));
        Assert.Contains("Next day", nextDay);
        Assert.DoesNotContain("Started with LMU", nextDay);

        var logs = Directory.GetFiles(_folder, "pitchief-*.log").Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(FileLoggerProvider.MaxFiles, logs.Count);
        Assert.Equal("pitchief-20260109.log", logs[0]);
        Assert.Equal("pitchief-20260122.log", logs[^1]);
        Assert.True(File.Exists(Path.Combine(_folder, "msi-4.19.5.8.log")));
    }

    [Fact]
    public void Ignores_levels_below_minimum()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 1, 21, 12, 0, 0, TimeSpan.Zero));
        using (var provider = new FileLoggerProvider(_folder, clock))
        {
            var logger = provider.CreateLogger("PitChief.Test");
            Assert.False(logger.IsEnabled(LogLevel.Debug));
            logger.LogDebug("hidden");
            logger.LogInformation("shown");
        }

        var text = File.ReadAllText(Path.Combine(_folder, "pitchief-20260121.log"));
        Assert.DoesNotContain("hidden", text);
        Assert.Contains("shown", text);
    }
}
