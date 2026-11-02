using PitChief.Core.Race;

namespace PitChief.Tests.Core;

public sealed class RaceModelTests
{
    [Fact]
    public void Sector_total_needs_all_three()
    {
        Assert.Equal(90.0, new SectorTimes(30, 30, 30).Total);
        Assert.Null(new SectorTimes(30, null, 30).Total);
    }

    [Fact]
    public void Empty_sectors_have_no_values() => Assert.Equal(new SectorTimes(null, null, null), SectorTimes.Empty);
}
