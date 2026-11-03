using PitChief.Telemetry.Comparison;

namespace PitChief.Tests.Comparison;

public sealed class CarNamesTests
{
    [Theory]
    [InlineData("ks_mazda_mx5_cup", "Mazda MX5 Cup", true)]     // AC: the rival's id vs the player's display name
    [InlineData("Team WRT 2026", "Team WRT 2026", true)]        // LMU: livery names on both sides
    [InlineData("ks_bmw_m3_e30", "Mazda MX5 Cup", false)]
    [InlineData(null, "Mazda MX5 Cup", false)]
    [InlineData("  Mazda   MX5_cup ", "mazda mx5 cup", true)]
    public void Car_names_are_compared_normalised(string? a, string b, bool same) => Assert.Equal(same, CarNames.Same(a, b));

    [Fact]
    public void Normalized_name_drops_the_kunos_prefix() => Assert.Equal("mazda mx5 cup", CarNames.Normalize("ks_mazda_mx5_cup"));
}
