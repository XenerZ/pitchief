using System.Text.Json.Nodes;
using PitChief.Voice;

namespace PitChief.Tests.Fakes;

/// <summary>
/// Starts fake voicegen processes. Each answers a command line with <see cref="Answer"/>; a process can die after
/// a command matching <see cref="DieOn"/>, or stay silent for commands matching <see cref="SilentOn"/>.
/// </summary>
public sealed class FakeVoiceProcessFactory : IVoiceProcessFactory
{
    public List<(string Python, string Script, IReadOnlyDictionary<string, string> Environment)> Starts { get; } = [];

    /// <summary>Every command line received, by all processes, in order.</summary>
    public List<JsonObject> Commands { get; } = [];

    /// <summary>The reply to a command (default: hello → cuda, voice → 20 s, say → ok 1.5 s).</summary>
    public Func<JsonObject, string?> Answer { get; set; } = Default;

    /// <summary>A process receiving a matching command exits without replying (a crash).</summary>
    public Func<JsonObject, bool> DieOn { get; set; } = _ => false;

    /// <summary>Commands for which the process never answers.</summary>
    public Func<JsonObject, bool> SilentOn { get; set; } = _ => false;

    public static string? Default(JsonObject cmd) => (string?)cmd["cmd"] switch
    {
        "hello" => """{"ok":true,"version":1,"device":"cuda","vram_total_gb":10.0}""",
        "voice" => """{"ok":true,"seconds":20.0}""",
        "say" => """{"ok":true,"ms":1000,"seconds":1.5}""",
        _ => null,
    };

    public IVoiceProcess Start(string python, string script, IReadOnlyDictionary<string, string> environment)
    {
        Starts.Add((python, script, environment));
        return new Process(this);
    }

    private sealed class Process(FakeVoiceProcessFactory owner) : IVoiceProcess
    {
        private readonly Queue<string> _replies = new();
        private readonly SemaphoreSlim _ready = new(0);

        public bool HasExited { get; private set; }

        public Task WriteLineAsync(string line, CancellationToken ct)
        {
            if (HasExited) throw new IOException("The process has exited.");
            var cmd = JsonNode.Parse(line)!.AsObject();
            lock (owner.Commands) owner.Commands.Add(cmd);
            if (owner.DieOn(cmd))
            {
                HasExited = true;
                _ready.Release();
                return Task.CompletedTask;
            }

            if (owner.SilentOn(cmd)) return Task.CompletedTask;
            if (owner.Answer(cmd) is { } reply)
            {
                lock (_replies) _replies.Enqueue(reply);
                _ready.Release();
            }

            return Task.CompletedTask;
        }

        public async Task<string?> ReadLineAsync(CancellationToken ct)
        {
            await _ready.WaitAsync(ct);
            lock (_replies) return _replies.Count > 0 ? _replies.Dequeue() : null;
        }

        public void Kill() => HasExited = true;

        public void Dispose() => _ready.Dispose();
    }
}
