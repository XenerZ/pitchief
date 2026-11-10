using PitChief.Core.Radio;
using PitChief.Voice;

namespace PitChief.Tests.Voice;

public sealed class RadioQueueTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 4, 12, 0, 0, TimeSpan.Zero);
    private readonly RadioQueue _queue = new();

    private static RadioCall Call(string id, RadioPriority priority, double t = 0)
        => new([new Phrase(id)], priority, At.AddSeconds(t));

    private static string? Id(RadioCall? call) => call is null ? null : ((Phrase)call.Parts[0]).Id;

    [Fact]
    public void Higher_priority_first_then_oldest()
    {
        _queue.Enqueue(Call("normal_old", RadioPriority.Normal, 0));
        _queue.Enqueue(Call("urgent", RadioPriority.Urgent, 0.2));
        _queue.Enqueue(Call("normal_new", RadioPriority.Normal, 0.1));
        _queue.Enqueue(Call("spot", RadioPriority.Spotter, 0.3));

        var now = At.AddSeconds(0.4);
        Assert.Equal<string?>(["spot", "urgent", "normal_old", "normal_new"],
            new List<string?> { Id(_queue.Next(now, calm: true)), Id(_queue.Next(now, true)), Id(_queue.Next(now, true)), Id(_queue.Next(now, true)) });
        Assert.Null(_queue.Next(now, true));
    }

    [Fact]
    public void Expired_calls_are_dropped()
    {
        _queue.Enqueue(Call("spot", RadioPriority.Spotter, 0));
        _queue.Enqueue(Call("normal", RadioPriority.Normal, 0));

        Assert.Null(_queue.Next(At.AddSeconds(8.5), calm: true));
        Assert.Equal(0, _queue.Count);
    }

    [Fact]
    public void Normal_calls_wait_for_calm_driving()
    {
        _queue.Enqueue(Call("normal", RadioPriority.Normal));

        Assert.Null(_queue.Next(At.AddSeconds(1), calm: false));
        Assert.Equal(1, _queue.Count);
        Assert.Equal("normal", Id(_queue.Next(At.AddSeconds(2), calm: true)));
    }

    [Fact]
    public void Urgent_calls_do_not_wait_for_calm()
    {
        _queue.Enqueue(Call("normal", RadioPriority.Normal));
        _queue.Enqueue(Call("urgent", RadioPriority.Urgent));

        Assert.Equal("urgent", Id(_queue.Next(At.AddSeconds(1), calm: false)));
        Assert.Null(_queue.Next(At.AddSeconds(1), calm: false));
    }

    [Fact]
    public void A_waiting_duplicate_is_ignored()
    {
        _queue.Enqueue(Call("spot_left", RadioPriority.Spotter, 0));
        _queue.Enqueue(Call("spot_left", RadioPriority.Spotter, 0.1));

        Assert.Equal(1, _queue.Count);
        _queue.Next(At.AddSeconds(0.2), true);
        _queue.Enqueue(Call("spot_left", RadioPriority.Spotter, 0.3));
        Assert.Equal(1, _queue.Count);
    }

    [Fact]
    public void A_waiting_spotter_call_interrupts_the_engineer()
    {
        Assert.False(_queue.ShouldInterrupt(RadioPriority.Normal));
        _queue.Enqueue(Call("urgent", RadioPriority.Urgent));
        Assert.True(_queue.ShouldInterrupt(RadioPriority.Normal));
        Assert.False(_queue.ShouldInterrupt(RadioPriority.Urgent));
        _queue.Enqueue(Call("spot", RadioPriority.Spotter));
        Assert.True(_queue.ShouldInterrupt(RadioPriority.Urgent));
        Assert.False(_queue.ShouldInterrupt(RadioPriority.Spotter));
    }

    [Fact]
    public void Clear_empties_the_queue()
    {
        _queue.Enqueue(Call("a", RadioPriority.Normal));
        _queue.Clear();

        Assert.Equal(0, _queue.Count);
    }
}
