using PitChief.Supervisor.Processes;

namespace PitChief.Tests.Supervisor;

public class CrewChiefCommandLineTests
{
    [Fact]
    public void Start_arguments()
        => Assert.Equal("-game LMU -profile \"LMU\" -skip_updates", CrewChiefCommandLine.Start("LMU", "LMU"));

    [Fact]
    public void Start_arguments_with_spaces_and_polish_characters()
        => Assert.Equal("-game ACC -profile \"Wyścig liga\" -skip_updates", CrewChiefCommandLine.Start("ACC", "Wyścig liga"));

    [Fact]
    public void Start_rejects_profile_name_with_quote()
        => Assert.Throws<ArgumentException>(() => CrewChiefCommandLine.Start("LMU", "a\"b"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Start_rejects_blank_profile_name(string? name)
        => Assert.ThrowsAny<ArgumentException>(() => CrewChiefCommandLine.Start("LMU", name!));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Start_rejects_blank_game_id(string? gameId)
        => Assert.ThrowsAny<ArgumentException>(() => CrewChiefCommandLine.Start(gameId!, "LMU"));

    [Fact]
    public void Exit_arguments() => Assert.Equal("-c_exit", CrewChiefCommandLine.Exit());
}
