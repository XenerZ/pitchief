using PitChief.Core.Input;

namespace PitChief.Tests.Fakes;

public sealed class FakeKeySender : IKeySender
{
    public List<int> Pressed { get; } = [];

    public bool Result { get; set; } = true;

    public Task<bool> PressAsync(int directInputKey, CancellationToken ct)
    {
        Pressed.Add(directInputKey);
        return Task.FromResult(Result);
    }
}
