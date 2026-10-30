using PitChief.Supervisor;

namespace PitChief.Tests.Supervisor;

public sealed class LogTailTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "PitChiefTests", Guid.NewGuid().ToString("N"));

    public LogTailTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string WriteLog(string name, IEnumerable<string> lines, DateTime lastWriteUtc)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllLines(path, lines);
        File.SetLastWriteTimeUtc(path, lastWriteUtc);
        return path;
    }

    [Fact]
    public void Returns_last_20_lines_of_newest_file()
    {
        // The newest file by write time wins, even though its name sorts first.
        WriteLog("b_older.txt", Enumerable.Range(1, 50).Select(i => $"old {i}"),
            new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc));
        var newest = WriteLog("a_newest.txt", Enumerable.Range(1, 30).Select(i => $"line {i}"),
            new DateTime(2026, 1, 1, 11, 0, 0, DateTimeKind.Utc));

        // CrewChief keeps its log open for writing while it runs.
        using var writer = new FileStream(newest, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);

        var tail = LogTail.FromNewestFile(_root);

        Assert.Equal(Enumerable.Range(11, 20).Select(i => $"line {i}"), tail);
    }

    [Fact]
    public void Returns_all_lines_when_file_is_shorter_than_requested()
    {
        WriteLog("console.txt", ["one", "two"], new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc));

        Assert.Equal(["one", "two"], LogTail.FromNewestFile(_root, 5));
    }

    [Fact]
    public void Returns_empty_when_folder_missing()
    {
        Assert.Empty(LogTail.FromNewestFile(Path.Combine(_root, "missing")));
    }

    [Fact]
    public void Returns_empty_when_folder_has_no_files()
    {
        Assert.Empty(LogTail.FromNewestFile(_root));
    }
}
