using PitChief.Core;

namespace PitChief.Tests.Core;

public sealed class AtomicFileTests : IDisposable
{
    private readonly string _folder =
        Path.Combine(Path.GetTempPath(), "PitChiefTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void WriteAllText_replaces_content_and_leaves_no_temp_files()
    {
        var path = Path.Combine(_folder, "data.txt");

        AtomicFile.WriteAllText(path, "first");
        AtomicFile.WriteAllText(path, "second");

        Assert.Equal("second", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(_folder));
    }
}
