namespace PitChief.Tests.UI;

/// <summary>
/// Tests that create real windows or change process-wide UI culture. They run one at a time and never in parallel with
/// any other test collection.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class UiCollection
{
    public const string Name = "UI";
}
