using System.IO.Compression;
using System.Security.Cryptography;
using PitChief.Voice;

namespace PitChief.Tests.Fakes;

/// <summary>"Downloads" a small uv zip (with uv.exe inside) to the asked file; nothing touches the network.</summary>
public sealed class FakeDownloader : IDownloader
{
    public byte[] Content { get; set; } = UvZip();

    public string ContentSha256 => Convert.ToHexString(SHA256.HashData(Content));

    public List<Uri> Urls { get; } = [];

    public Task DownloadAsync(Uri url, string file, IProgress<double> progress, CancellationToken ct)
    {
        Urls.Add(url);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, Content);
        progress.Report(1);
        return Task.CompletedTask;
    }

    public static byte[] UvZip()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var w = new StreamWriter(zip.CreateEntry("uv.exe").Open());
            w.Write("fake uv");
        }

        return ms.ToArray();
    }
}

/// <summary>Runs nothing: records the command and answers 0, after <see cref="Hold"/> when it is set.</summary>
public sealed class FakeCommandRunner : ICommandRunner
{
    public List<(string Exe, IReadOnlyList<string> Args)> Calls { get; } = [];

    /// <summary>Every command waits for this before it ends (to watch an install in progress).</summary>
    public TaskCompletionSource? Hold { get; set; }

    public async Task<int> RunAsync(string exe, IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, Action<string> output, CancellationToken ct)
    {
        lock (Calls) Calls.Add((exe, args));
        if (Hold is { } hold) await hold.Task.WaitAsync(ct);
        return 0;
    }
}
