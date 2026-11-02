using PitChief.Core;

namespace PitChief.Tests.Core;

public sealed class AcCrewChiefExCheckTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), "PitChiefTests", Guid.NewGuid().ToString("N"), "python.ini");

    public void Dispose()
    {
        if (Directory.Exists(Path.GetDirectoryName(_file))) Directory.Delete(Path.GetDirectoryName(_file)!, recursive: true);
    }

    [Theory]
    [InlineData("[CREWCHIEFEX]\nACTIVE=1\n\n[RACELABLIB]\nACTIVE=1", true)]   // the user's file (step 0)
    [InlineData("[CREWCHIEFEX]\nACTIVE=0", false)]
    [InlineData("[crewchiefex]\n active = 1 ", true)]
    [InlineData("[RACELABLIB]\nACTIVE=1", false)]
    [InlineData("[CREWCHIEFEX]\n[OTHER]\nACTIVE=1", false)]
    public void Reads_the_app_switch(string ini, bool expected)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        File.WriteAllText(_file, ini);

        Assert.Equal(expected, AcCrewChiefExCheck.IsActive(_file));
    }

    [Fact]
    public void Missing_file_is_unknown() => Assert.Null(AcCrewChiefExCheck.IsActive(_file));
}
