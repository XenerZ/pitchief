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

    /// <summary>What the process wrote to stderr (its last lines).</summary>
    public string Errors { get; set; } = "";

    /// <summary>Commands for which the process never answers.</summary>
    public Func<JsonObject, bool> SilentOn { get; set; } = _ => false;

    /// <summary>Lines the process prints before its answer (a library's own output, a late answer to an old command).</summary>
    public Func<JsonObject, IEnumerable<string>> Before { get; set; } = _ => [];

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

        public string Errors => owner.Errors;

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

            foreach (var noise in owner.Before(cmd)) Reply(noise);
            if (owner.SilentOn(cmd)) return Task.CompletedTask;
            if (owner.Answer(cmd) is { } reply)
            {
                // Like voicegen.py: the answer carries the command's id.
                var answer = JsonNode.Parse(reply)!.AsObject();
                if (cmd["id"] is { } id && !answer.ContainsKey("id")) answer["id"] = id.DeepClone();
                Reply(answer.ToJsonString());
            }

            return Task.CompletedTask;
        }

        private void Reply(string line)
        {
            lock (_replies) _replies.Enqueue(line);
            _ready.Release();
        }

        // Like a Windows pipe under StreamReader: a cancelled read keeps waiting underneath, and reading again while it
        // waits throws "The stream is currently in use by a previous operation on the stream."
        public Task<string?> ReadLineAsync(CancellationToken ct)
        {
            if (_pending is { IsCompleted: false })
                throw new InvalidOperationException("The stream is currently in use by a previous operation on the stream.");
            _pending = ReadCoreAsync();
            return _pending.WaitAsync(ct);
        }

        private Task<string?>? _pending;

        private async Task<string?> ReadCoreAsync()
        {
            await _ready.WaitAsync();
            lock (_replies) return _replies.Count > 0 ? _replies.Dequeue() : null;
        }

        public void Kill()
        {
            HasExited = true;
            _ready.Release();
        }

        public void Dispose() => _ready.Dispose();
    }
}
