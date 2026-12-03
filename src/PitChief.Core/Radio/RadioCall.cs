using System.Globalization;

namespace PitChief.Core.Radio;

/// <summary>Who speaks over whom: a higher priority plays first and cuts a lower one.</summary>
public enum RadioPriority
{
    Normal = 0,
    Urgent = 1,
    Spotter = 2,
}

/// <summary>One piece of a radio call, in the order it is spoken; the voice pack turns it into recorded clips.</summary>
public abstract record RadioPart
{
    internal abstract string KeyText { get; }
}

/// <summary>A recorded phrase by its id (<see cref="PhraseIds"/>).</summary>
public sealed record Phrase(string Id) : RadioPart
{
    internal override string KeyText => Id;
}

/// <summary>A gap in seconds, spoken with its unit ("jeden przecinek dwa sekundy").</summary>
public sealed record Seconds(double Value) : RadioPart
{
    internal override string KeyText => "s:" + Value.ToString("0.0", CultureInfo.InvariantCulture);
}

/// <summary>A position in the standings ("jesteś trzeci").</summary>
public sealed record Ordinal(int Value) : RadioPart
{
    internal override string KeyText => "p:" + Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>A lap time in seconds ("jeden dwadzieścia trzy i cztery").</summary>
public sealed record LapTime(double Seconds) : RadioPart
{
    internal override string KeyText => "t:" + Seconds.ToString("0.0", CultureInfo.InvariantCulture);
}

/// <summary>A message for the driver's headset: what to say, how urgent, and when it was decided.</summary>
public sealed record RadioCall(IReadOnlyList<RadioPart> Parts, RadioPriority Priority, DateTimeOffset At)
{
    /// <summary>The same words give the same key (the time does not count): a waiting duplicate is not queued again.</summary>
    public string Key => string.Join('|', Parts.Select(p => p.KeyText));

    /// <summary>How long the call may wait before it is stale; null = the priority's default (see <see cref="ExpiresAt"/>).</summary>
    public TimeSpan? Life { get; init; }

    /// <summary>After this the call is stale and dropped unsaid: its <see cref="Life"/>, else spotter 1 s, urgent 15 s, normal 8 s.</summary>
    public DateTimeOffset ExpiresAt => At + Life ?? At + Priority switch
    {
        RadioPriority.Spotter => TimeSpan.FromSeconds(1),
        RadioPriority.Urgent => TimeSpan.FromSeconds(15),
        _ => TimeSpan.FromSeconds(8),
    };
}
