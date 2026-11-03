using PitChief.Core.Input;

namespace PitChief.Tests.Fakes;

public sealed class FakeKeySender : IKeySender
{
    public List<int> Pressed { get; } = [];

    public bool Result { get; set; } = true;

    public bool Press(int directInputKey)
    {
        Pressed.Add(directInputKey);
        return Result;
    }
}
